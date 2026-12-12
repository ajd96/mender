using System.Collections.Frozen;
using System.Globalization;
using System.Text;

namespace Mender.Hl7.V2.Transform;

/// <summary>
/// A lookup table used by <c>map</c> steps. Register implementations in dependency injection, or pass them to
/// <see cref="TransformCompiler"/>; transform files name a table and never load one themselves.
/// Implementations must be safe to call from several threads at once.
/// </summary>
public interface IValueMap
{
    /// <summary>The name used by <c>{ "map": { "table": ... } }</c>.</summary>
    string Name { get; }

    /// <summary>Looks up <paramref name="key"/> (plain, unescaped text).</summary>
    bool TryGetValue(string key, out string value);
}

/// <summary>A value map held in memory. Immutable once created.</summary>
public sealed class InMemoryValueMap : IValueMap
{
    private readonly FrozenDictionary<string, string> _entries;

    /// <summary>Creates a map from key and value pairs.</summary>
    /// <param name="name">The table name.</param>
    /// <param name="entries">Keys and values. A key that appears twice is API misuse.</param>
    /// <param name="ignoreCase">Match keys ignoring case (ordinal). Default false.</param>
    /// <exception cref="ArgumentException">A key appears twice, or the name is empty.</exception>
    public InMemoryValueMap(string name, IEnumerable<KeyValuePair<string, string>> entries, bool ignoreCase = false)
    {
        ArgumentException.ThrowIfNullOrEmpty(name);
        ArgumentNullException.ThrowIfNull(entries);
        var comparer = ignoreCase ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;
        var dictionary = new Dictionary<string, string>(comparer);
        foreach (var (key, value) in entries)
        {
            if (!dictionary.TryAdd(key, value))
            {
                throw new ArgumentException("A key appears more than once in value map '" + name + "'.", nameof(entries));
            }
        }

        Name = name;
        _entries = dictionary.ToFrozenDictionary(comparer);
    }

    /// <inheritdoc />
    public string Name { get; }

    /// <summary>Number of entries.</summary>
    public int Count => _entries.Count;

    /// <inheritdoc />
    public bool TryGetValue(string key, out string value) => _entries.TryGetValue(key, out value!);

    /// <summary>A PHI-free summary.</summary>
    public override string ToString() => $"InMemoryValueMap {Name} [{Count} entries]";
}

/// <summary>Options for <see cref="CsvValueMap"/>.</summary>
public sealed class CsvValueMapOptions
{
    /// <summary>Field separator. Default comma.</summary>
    public char Separator { get; init; } = ',';

    /// <summary>True (the default) when the first row is a header and is skipped.</summary>
    public bool HasHeader { get; init; } = true;

    /// <summary>Zero-based column holding the key. Default 0.</summary>
    public int KeyColumn { get; init; }

    /// <summary>Zero-based column holding the value. Default 1.</summary>
    public int ValueColumn { get; init; } = 1;

    /// <summary>Match keys ignoring case (ordinal). Default false.</summary>
    public bool IgnoreCase { get; init; }

    /// <summary>Largest file accepted, in bytes. Default 16 MiB.</summary>
    public long MaxFileBytes { get; init; } = 16L * 1024 * 1024;

    /// <summary>
    /// How often a lookup checks whether the file changed. Default five seconds; <see cref="TimeSpan.Zero"/>
    /// checks on every lookup, and <see cref="Timeout.InfiniteTimeSpan"/> never reloads.
    /// </summary>
    public TimeSpan ReloadCheckInterval { get; init; } = TimeSpan.FromSeconds(5);

    /// <summary>Clock for reload checks. Tests replace it.</summary>
    public TimeProvider TimeProvider { get; init; } = TimeProvider.System;
}

/// <summary>
/// A value map read from a CSV file (RFC 4180 quoting), reloaded when the file changes. A reload that fails
/// keeps the previous table and records why in <see cref="LastReloadDiagnostics"/>, so a bad edit never empties a live map.
/// </summary>
/// <remarks>Replace the file atomically (write a new file, then rename it over the old one): a reload that runs while
/// the file is half written sees only the rows written so far. On Windows the rename can fail with access denied while
/// a reload is reading the file (for a few milliseconds), so the writer should retry it.</remarks>
public sealed class CsvValueMap : IValueMap
{
    private readonly string _path;
    private readonly CsvValueMapOptions _options;
    private readonly Lock _reloadLock = new();
    private volatile Snapshot _snapshot;
    private long _lastCheck;
    private IReadOnlyList<Hl7Diagnostic> _lastReloadDiagnostics = [];

    private CsvValueMap(string name, string path, CsvValueMapOptions options, Snapshot snapshot)
    {
        Name = name;
        _path = path;
        _options = options;
        _snapshot = snapshot;
        _lastCheck = options.TimeProvider.GetTimestamp();
    }

    /// <inheritdoc />
    public string Name { get; }

    /// <summary>Number of entries in the current table.</summary>
    public int Count => _snapshot.Entries.Count;

    /// <summary>How many times the table has been loaded, starting at 1.</summary>
    public int LoadCount => _snapshot.LoadCount;

    /// <summary>Why the last reload failed; empty when it succeeded. Never contains values.</summary>
    public IReadOnlyList<Hl7Diagnostic> LastReloadDiagnostics => Volatile.Read(ref _lastReloadDiagnostics);

    /// <summary>Loads a map. Problems in the file are returned as diagnostics, not thrown.</summary>
    /// <exception cref="IOException">The file cannot be read.</exception>
    public static Result<CsvValueMap> Load(string name, string path, CsvValueMapOptions? options = null)
    {
        ArgumentException.ThrowIfNullOrEmpty(name);
        ArgumentException.ThrowIfNullOrEmpty(path);
        options ??= new CsvValueMapOptions();
        if (options.KeyColumn < 0 || options.ValueColumn < 0 || options.KeyColumn == options.ValueColumn)
        {
            throw new ArgumentException("KeyColumn and ValueColumn must be different, non-negative columns.", nameof(options));
        }

        var full = Path.GetFullPath(path);
        var loaded = Read(full, options, loadCount: 1);
        return loaded.TryGetValue(out var snapshot)
            ? Result<CsvValueMap>.Success(new CsvValueMap(name, full, options, snapshot))
            : Result<CsvValueMap>.Failure(loaded.Diagnostics);
    }

    /// <inheritdoc />
    public bool TryGetValue(string key, out string value)
    {
        ReloadIfDue();
        return _snapshot.Entries.TryGetValue(key, out value!);
    }

    /// <summary>
    /// Reloads the file now if it changed since the last load. Returns true when a new table was loaded.
    /// On failure the previous table stays in use and <see cref="LastReloadDiagnostics"/> says why.
    /// </summary>
    public bool Reload()
    {
        lock (_reloadLock)
        {
            _lastCheck = _options.TimeProvider.GetTimestamp();
            FileStamp stamp;
            try
            {
                stamp = FileStamp.Of(_path);
            }
            catch (IOException)
            {
                Volatile.Write(ref _lastReloadDiagnostics, [Hl7Diagnostic.Error(TransformDiagnosticCodes.ValueMapUnreadable, "The value map file could not be read; the previous table is still in use.")]);
                return false;
            }

            if (stamp == _snapshot.Stamp)
            {
                return false;
            }

            Result<Snapshot> loaded;
            try
            {
                loaded = Read(_path, _options, _snapshot.LoadCount + 1);
            }
            catch (IOException)
            {
                Volatile.Write(ref _lastReloadDiagnostics, [Hl7Diagnostic.Error(TransformDiagnosticCodes.ValueMapUnreadable, "The value map file could not be read; the previous table is still in use.")]);
                return false;
            }
            catch (UnauthorizedAccessException)
            {
                Volatile.Write(ref _lastReloadDiagnostics, [Hl7Diagnostic.Error(TransformDiagnosticCodes.ValueMapUnreadable, "The value map file could not be read; the previous table is still in use.")]);
                return false;
            }

            if (!loaded.TryGetValue(out var snapshot))
            {
                // Remember the bad stamp so the same broken file is not parsed on every lookup.
                _snapshot = _snapshot with { Stamp = stamp };
                Volatile.Write(ref _lastReloadDiagnostics, loaded.Diagnostics);
                return false;
            }

            _snapshot = snapshot;
            Volatile.Write(ref _lastReloadDiagnostics, []);
            return true;
        }
    }

    /// <summary>A PHI-free summary.</summary>
    public override string ToString() => $"CsvValueMap {Name} [{Count} entries, load {LoadCount}]";

    private void ReloadIfDue()
    {
        var interval = _options.ReloadCheckInterval;
        if (interval == Timeout.InfiniteTimeSpan ||
            (interval > TimeSpan.Zero && _options.TimeProvider.GetElapsedTime(Interlocked.Read(ref _lastCheck)) < interval))
        {
            return;
        }

        Reload();
    }

    private static Result<Snapshot> Read(string path, CsvValueMapOptions options, int loadCount)
    {
        var stamp = FileStamp.Of(path);
        if (stamp.Length > options.MaxFileBytes)
        {
            return Result<Snapshot>.Failure(Hl7Diagnostic.Error(TransformDiagnosticCodes.ValueMapTooLarge, "The value map file is larger than the configured limit."));
        }

        // Share write and delete access, so the file can be deleted or rewritten while a reload is reading it.
        string text;
        using (var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
        using (var reader = new StreamReader(stream, Encoding.UTF8, detectEncodingFromByteOrderMarks: true))
        {
            text = reader.ReadToEnd();
        }
        var comparer = options.IgnoreCase ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;
        var entries = new Dictionary<string, string>(comparer);
        var errors = new List<Hl7Diagnostic>();
        var needed = Math.Max(options.KeyColumn, options.ValueColumn) + 1;
        var first = true;
        foreach (var (line, fields, error) in CsvReader.Rows(text, options.Separator))
        {
            var location = "line " + line.ToString(CultureInfo.InvariantCulture);
            if (error is not null)
            {
                errors.Add(Hl7Diagnostic.Error(TransformDiagnosticCodes.ValueMapInvalid, error, location));
                break;
            }

            if (first && options.HasHeader)
            {
                first = false;
                continue;
            }

            first = false;
            if (fields.Count == 1 && fields[0].Length == 0)
            {
                continue; // blank line
            }

            if (fields.Count < needed)
            {
                errors.Add(Hl7Diagnostic.Error(TransformDiagnosticCodes.ValueMapInvalid, "The row has too few columns.", location));
                continue;
            }

            if (!entries.TryAdd(fields[options.KeyColumn], fields[options.ValueColumn]))
            {
                errors.Add(Hl7Diagnostic.Error(TransformDiagnosticCodes.ValueMapDuplicateKey, "The key on this row already appears on an earlier row.", location));
            }
        }

        return errors.Count > 0
            ? Result<Snapshot>.Failure(errors)
            : Result<Snapshot>.Success(new Snapshot(entries.ToFrozenDictionary(comparer), stamp, loadCount));
    }

    private sealed record Snapshot(FrozenDictionary<string, string> Entries, FileStamp Stamp, int LoadCount);

    private readonly record struct FileStamp(long Length, DateTime LastWriteUtc)
    {
        public static FileStamp Of(string path)
        {
            var info = new FileInfo(path);
            if (!info.Exists)
            {
                throw new FileNotFoundException("The value map file does not exist.", path);
            }

            return new FileStamp(info.Length, info.LastWriteTimeUtc);
        }
    }
}

/// <summary>A small RFC 4180 reader: quoted fields, doubled quotes, CRLF or LF line ends.</summary>
internal static class CsvReader
{
    public static IEnumerable<(int Line, List<string> Fields, string? Error)> Rows(string text, char separator)
    {
        var i = 0;
        var line = 1;
        if (text.Length > 0 && text[0] == '﻿')
        {
            i = 1;
        }

        while (i < text.Length)
        {
            var rowLine = line;
            var fields = new List<string>();
            var field = new StringBuilder();
            string? error = null;
            var endOfRow = false;
            while (!endOfRow)
            {
                if (i < text.Length && text[i] == '"')
                {
                    i++;
                    var closed = false;
                    while (i < text.Length)
                    {
                        var c = text[i];
                        if (c == '"')
                        {
                            if (i + 1 < text.Length && text[i + 1] == '"')
                            {
                                field.Append('"');
                                i += 2;
                                continue;
                            }

                            i++;
                            closed = true;
                            break;
                        }

                        if (c == '\n')
                        {
                            line++;
                        }

                        field.Append(c);
                        i++;
                    }

                    if (!closed)
                    {
                        error = "A quoted field is not closed.";
                        break;
                    }

                    if (i < text.Length && text[i] != separator && text[i] != '\r' && text[i] != '\n')
                    {
                        error = "Unexpected text after a closing quote.";
                        break;
                    }
                }
                else
                {
                    while (i < text.Length && text[i] != separator && text[i] != '\r' && text[i] != '\n')
                    {
                        if (text[i] == '"')
                        {
                            error = "A quote inside an unquoted field.";
                            break;
                        }

                        field.Append(text[i++]);
                    }

                    if (error is not null)
                    {
                        break;
                    }
                }

                fields.Add(field.ToString());
                field.Clear();
                if (i >= text.Length)
                {
                    endOfRow = true;
                }
                else if (text[i] == separator)
                {
                    i++;
                }
                else
                {
                    if (text[i] == '\r' && i + 1 < text.Length && text[i + 1] == '\n')
                    {
                        i++;
                    }

                    i++;
                    line++;
                    endOfRow = true;
                }
            }

            yield return (rowLine, fields, error);
            if (error is not null)
            {
                yield break;
            }
        }
    }
}
