using System.Globalization;
using System.Text;
using System.Text.Json;
using Mender.Hl7.V2.Transform.Internal;

namespace Mender.Hl7.V2.Transform;

/// <summary>
/// Compiles transform definitions (JSON) into <see cref="ITransform"/> plans. Compilation validates the
/// definition against the schema in <c>schema/transform.schema.json</c>, parses every path and condition,
/// and resolves custom steps, so a compiled transform never fails for a reason the definition could have shown.
/// </summary>
/// <remarks>
/// There is no scripting (ADR-018): conditions use a small predicate language, and C# code runs only through
/// <see cref="ITransformStep"/> implementations passed to the constructor, normally from dependency injection.
/// </remarks>
public sealed class TransformCompiler
{
    private static readonly string[] s_stepKinds = ["set", "clear", "null", "copy", "move", "add", "remove", "moveSegment", "forEach", "custom", "map", "replace"];

    private readonly TransformCompilerOptions _options;
    private readonly Dictionary<string, ITransformStep> _customSteps = new(StringComparer.Ordinal);
    private readonly Dictionary<string, IValueMap> _valueMaps = new(StringComparer.Ordinal);

    /// <summary>Creates a compiler.</summary>
    /// <param name="options">Limits and trusted locations; <see cref="TransformCompilerOptions.Default"/> when null.</param>
    /// <param name="customSteps">Steps that <c>custom</c> may name.</param>
    /// <param name="valueMaps">Tables that <c>map</c> may name.</param>
    /// <exception cref="ArgumentException">Two custom steps, or two value maps, have the same name.</exception>
    public TransformCompiler(TransformCompilerOptions? options = null, IEnumerable<ITransformStep>? customSteps = null, IEnumerable<IValueMap>? valueMaps = null)
    {
        foreach (var map in valueMaps ?? [])
        {
            if (!_valueMaps.TryAdd(map.Name, map))
            {
                throw new ArgumentException($"Two value maps are named '{map.Name}'.", nameof(valueMaps));
            }
        }

        _options = options ?? TransformCompilerOptions.Default;
        foreach (var step in customSteps ?? [])
        {
            if (!_customSteps.TryAdd(step.Name, step))
            {
                throw new ArgumentException($"Two custom transform steps are named '{step.Name}'.", nameof(customSteps));
            }
        }
    }

    /// <summary>Compiles a definition from JSON text.</summary>
    public Result<ITransform> Compile(string json)
    {
        ArgumentNullException.ThrowIfNull(json);
        if (Encoding.UTF8.GetMaxByteCount(json.Length) > _options.MaxDefinitionBytes &&
            Encoding.UTF8.GetByteCount(json) > _options.MaxDefinitionBytes)
        {
            return TooLarge();
        }

        return CompileCore(Encoding.UTF8.GetBytes(json));
    }

    /// <summary>Compiles a definition from UTF-8 JSON.</summary>
    public Result<ITransform> Compile(ReadOnlySpan<byte> utf8Json)
    {
        if (utf8Json.Length > _options.MaxDefinitionBytes)
        {
            return TooLarge();
        }

        return CompileCore(utf8Json.ToArray());
    }

    /// <summary>
    /// Loads and compiles a definition file. The file must be inside one of
    /// <see cref="TransformCompilerOptions.TrustedDirectories"/> (after resolving links) and no larger than
    /// <see cref="TransformCompilerOptions.MaxDefinitionBytes"/>.
    /// </summary>
    /// <exception cref="IOException">The file cannot be read.</exception>
    public Result<ITransform> LoadFile(string path)
    {
        ArgumentException.ThrowIfNullOrEmpty(path);
        var full = Path.GetFullPath(path);
        var info = new FileInfo(full);
        var resolved = info.LinkTarget is null ? full : info.ResolveLinkTarget(returnFinalTarget: true)?.FullName ?? full;
        if (!IsTrusted(full) || !IsTrusted(resolved))
        {
            return Result<ITransform>.Failure(Hl7Diagnostic.Error(
                TransformDiagnosticCodes.UntrustedLocation,
                "Transform files load only from the configured trusted directories."));
        }

        if (new FileInfo(resolved).Length > _options.MaxDefinitionBytes)
        {
            return TooLarge();
        }

        return CompileCore(File.ReadAllBytes(resolved));
    }

    private bool IsTrusted(string fullPath)
    {
        var comparison = OperatingSystem.IsWindows() || OperatingSystem.IsMacOS()
            ? StringComparison.OrdinalIgnoreCase
            : StringComparison.Ordinal;
        foreach (var directory in _options.TrustedDirectories)
        {
            var root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(directory)) + Path.DirectorySeparatorChar;
            if (fullPath.StartsWith(root, comparison))
            {
                return true;
            }
        }

        return false;
    }

    private Result<ITransform> TooLarge() =>
        Result<ITransform>.Failure(Hl7Diagnostic.Error(
            TransformDiagnosticCodes.DefinitionTooLarge,
            "The transform definition is larger than the configured limit."));

    private Result<ITransform> CompileCore(byte[] utf8)
    {
        // JsonDocument checks UTF-8 only when a string is read, which would throw mid-compile.
        if (!System.Text.Unicode.Utf8.IsValid(utf8))
        {
            return Result<ITransform>.Failure(Hl7Diagnostic.Error(
                TransformDiagnosticCodes.InvalidJson,
                "The transform definition is not valid UTF-8."));
        }

        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(utf8, new JsonDocumentOptions
            {
                AllowTrailingCommas = true,
                CommentHandling = JsonCommentHandling.Skip,
                MaxDepth = 64,
            });
        }
        catch (JsonException ex)
        {
            // The exception text can quote the input, so only its position is reported.
            var location = ex.LineNumber is { } line
                ? string.Create(CultureInfo.InvariantCulture, $"line {line + 1}, byte {(ex.BytePositionInLine ?? 0) + 1}")
                : null;
            return Result<ITransform>.Failure(Hl7Diagnostic.Error(
                TransformDiagnosticCodes.InvalidJson,
                "The transform definition is not valid JSON.",
                location));
        }

        using (document)
        {
            var session = new Session(this);
            var transform = session.CompileRoot(document.RootElement);
            return transform is null || session.Errors.Count > 0
                ? Result<ITransform>.Failure(session.Errors)
                : Result<ITransform>.Success(transform);
        }
    }

    /// <summary>One compilation: collects every error instead of stopping at the first.</summary>
    private sealed class Session(TransformCompiler compiler)
    {
        private string _transformName = string.Empty;

        public List<Hl7Diagnostic> Errors { get; } = [];

        private TransformCompilerOptions Options => compiler._options;

        public CompiledTransform? CompileRoot(JsonElement root)
        {
            if (root.ValueKind != JsonValueKind.Object)
            {
                Error(TransformDiagnosticCodes.InvalidPropertyValue, "The definition must be a JSON object.", "$");
                return null;
            }

            CheckProperties(root, "$", ["$schema", "transform", "description", "appliesTo", "policy", "budget", "steps"]);

            var name = RequiredString(root, "transform", "$");
            if (name is not null && !IsValidName(name))
            {
                Error(TransformDiagnosticCodes.InvalidPropertyValue, "The transform name must be 1 to 128 letters, digits, '.', '_' or '-'.", "transform");
            }

            _transformName = name ?? string.Empty;
            OptionalString(root, "description", "$");

            IReadOnlyList<string> versions = [];
            IReadOnlyList<string> messageTypes = [];
            if (root.TryGetProperty("appliesTo", out var appliesTo))
            {
                if (appliesTo.ValueKind != JsonValueKind.Object)
                {
                    Error(TransformDiagnosticCodes.InvalidPropertyValue, "appliesTo must be an object.", "appliesTo");
                }
                else
                {
                    CheckProperties(appliesTo, "appliesTo", ["versions", "messageTypes"]);
                    versions = StringArray(appliesTo, "versions", "appliesTo");
                    messageTypes = StringArray(appliesTo, "messageTypes", "appliesTo");
                }
            }

            var strict = false;
            if (OptionalString(root, "policy", "$") is { } policy)
            {
                switch (policy)
                {
                    case "lenient":
                        break;
                    case "strict":
                        strict = true;
                        break;
                    default:
                        Error(TransformDiagnosticCodes.InvalidPropertyValue, "policy must be 'lenient' or 'strict'.", "policy");
                        break;
                }
            }

            var budget = Options.DefaultBudget;
            if (root.TryGetProperty("budget", out var budgetElement))
            {
                budget = CompileBudget(budgetElement) ?? budget;
            }

            StepNode[] steps = [];
            if (!root.TryGetProperty("steps", out var stepsElement))
            {
                Error(TransformDiagnosticCodes.MissingProperty, "The 'steps' property is required.", "$");
            }
            else
            {
                steps = CompileSteps(stepsElement, "steps", depth: 0);
            }

            return Errors.Count > 0 || name is null
                ? null
                : new CompiledTransform(name, versions, messageTypes, strict, budget, Options.TimeProvider, steps);
        }

        private TransformBudget? CompileBudget(JsonElement element)
        {
            if (element.ValueKind != JsonValueKind.Object)
            {
                Error(TransformDiagnosticCodes.InvalidPropertyValue, "budget must be an object.", "budget");
                return null;
            }

            CheckProperties(element, "budget", ["maxOperations", "maxDurationMs"]);
            var defaults = Options.DefaultBudget;
            var operations = PositiveInt(element, "maxOperations", "budget") ?? defaults.MaxOperations;
            var duration = PositiveInt(element, "maxDurationMs", "budget") is { } ms ? TimeSpan.FromMilliseconds(ms) : defaults.MaxDuration;
            return new TransformBudget { MaxOperations = operations, MaxDuration = duration, MaxWrittenCharacters = defaults.MaxWrittenCharacters };
        }

        private StepNode[] CompileSteps(JsonElement element, string location, int depth)
        {
            if (element.ValueKind != JsonValueKind.Array)
            {
                Error(TransformDiagnosticCodes.InvalidPropertyValue, "steps must be an array.", location);
                return [];
            }

            var result = new List<StepNode>();
            var index = 0;
            foreach (var item in element.EnumerateArray())
            {
                var stepLocation = string.Create(CultureInfo.InvariantCulture, $"{location}[{index++}]");
                if (CompileStep(item, stepLocation, depth) is { } step)
                {
                    result.Add(step);
                }
            }

            return [.. result];
        }

        private StepNode? CompileStep(JsonElement element, string location, int depth)
        {
            if (element.ValueKind != JsonValueKind.Object)
            {
                Error(TransformDiagnosticCodes.InvalidPropertyValue, "A step must be an object with one property naming its kind.", location);
                return null;
            }

            var count = 0;
            JsonProperty kind = default;
            foreach (var property in element.EnumerateObject())
            {
                kind = property;
                count++;
            }

            if (count != 1)
            {
                Error(TransformDiagnosticCodes.InvalidPropertyValue, "A step must have exactly one property naming its kind.", location);
                return null;
            }

            if (Array.IndexOf(s_stepKinds, kind.Name) < 0)
            {
                Error(TransformDiagnosticCodes.UnknownStep, "Unknown step kind.", location);
                return null;
            }

            var body = kind.Value;
            var at = location + "." + kind.Name;
            if (body.ValueKind != JsonValueKind.Object)
            {
                Error(TransformDiagnosticCodes.InvalidPropertyValue, "A step's parameters must be an object.", at);
                return null;
            }

            var label = OptionalString(body, "name", at) ?? (_transformName + "/" + at);
            var when = CompileWhen(body, at);
            switch (kind.Name)
            {
                case "set":
                {
                    CheckProperties(body, at, ["path", "value", "raw", "when", "name"]);
                    var path = RequiredPath(body, "path", at, allowAppend: true);
                    var value = RequiredString(body, "value", at);
                    var raw = OptionalBool(body, "raw", at) ?? false;
                    return path is null || value is null
                        ? null
                        : new ValueStep(at, label, when, ValueOperation.Set, path, value, raw ? EscapeMode.Raw : EscapeMode.Escape);
                }

                case "clear":
                case "null":
                {
                    CheckProperties(body, at, ["path", "when", "name"]);
                    var path = RequiredPath(body, "path", at, allowAppend: false);
                    var operation = kind.Name == "clear" ? ValueOperation.Clear : ValueOperation.Null;
                    return path is null ? null : new ValueStep(at, label, when, operation, path, null, EscapeMode.Escape);
                }

                case "copy":
                case "move":
                {
                    CheckProperties(body, at, ["from", "to", "when", "name"]);
                    var from = RequiredPath(body, "from", at, allowAppend: false);
                    var to = RequiredPath(body, "to", at, allowAppend: true);
                    return from is null || to is null ? null : new CopyStep(at, label, when, from, to, move: kind.Name == "move");
                }

                case "add":
                    return CompileAdd(body, at, label, when);

                case "remove":
                {
                    CheckProperties(body, at, ["segment", "when", "name"]);
                    var segment = RequiredSegment(body, "segment", at, allowMsh: false);
                    return segment is null ? null : new RemoveSegmentStep(at, label, when, segment.Value);
                }

                case "moveSegment":
                {
                    CheckProperties(body, at, ["segment", "after", "when", "name"]);
                    var segment = RequiredSegment(body, "segment", at, allowMsh: false);
                    var after = RequiredSegment(body, "after", at, allowMsh: true);
                    return segment is null || after is null ? null : new MoveSegmentStep(at, label, when, segment.Value, after.Value);
                }

                case "forEach":
                    return CompileForEach(body, at, label, when, depth);

                case "custom":
                {
                    CheckProperties(body, at, ["name", "when"]);
                    var name = RequiredString(body, "name", at);
                    if (name is null)
                    {
                        return null;
                    }

                    if (!compiler._customSteps.TryGetValue(name, out var step))
                    {
                        Error(TransformDiagnosticCodes.UnknownCustomStep, "No custom step with this name is registered.", at);
                        return null;
                    }

                    return new CustomStep(at, name, when, step);
                }

                case "map":
                    return CompileMap(body, at, label, when);

                default:
                    return CompileReplace(body, at, label, when);
            }
        }

        private MapStep? CompileMap(JsonElement body, string at, string label, Predicate? when)
        {
            CheckProperties(body, at, ["path", "table", "onMissing", "default", "when", "name"]);
            var path = RequiredPath(body, "path", at, allowAppend: false);
            var tableName = RequiredString(body, "table", at);
            IValueMap? table = null;
            if (tableName is not null && !compiler._valueMaps.TryGetValue(tableName, out table))
            {
                Error(TransformDiagnosticCodes.UnknownValueMap, "No value map with this name is registered.", at + ".table");
            }

            var onMissing = MissingValueAction.Keep;
            switch (OptionalString(body, "onMissing", at))
            {
                case null:
                case "keep":
                    break;
                case "clear":
                    onMissing = MissingValueAction.Clear;
                    break;
                case "null":
                    onMissing = MissingValueAction.Null;
                    break;
                case "default":
                    onMissing = MissingValueAction.Default;
                    break;
                case "reject":
                    onMissing = MissingValueAction.Reject;
                    break;
                default:
                    Error(TransformDiagnosticCodes.InvalidPropertyValue, "onMissing must be 'keep', 'clear', 'null', 'default' or 'reject'.", at + ".onMissing");
                    break;
            }

            var defaultValue = OptionalString(body, "default", at);
            if ((onMissing == MissingValueAction.Default) != (defaultValue is not null))
            {
                Error(TransformDiagnosticCodes.InvalidPropertyValue, "'default' is required with onMissing 'default' and allowed only with it.", at);
                return null;
            }

            return path is null || table is null ? null : new MapStep(at, label, when, path, table, onMissing, defaultValue);
        }

        private ReplaceStep? CompileReplace(JsonElement body, string at, string label, Predicate? when)
        {
            CheckProperties(body, at, ["path", "pattern", "with", "when", "name"]);
            var path = RequiredPath(body, "path", at, allowAppend: false);
            var pattern = RequiredString(body, "pattern", at);
            var with = RequiredString(body, "with", at);
            System.Text.RegularExpressions.Regex? regex = null;
            if (pattern is not null)
            {
                if (pattern.Length > Options.MaxPredicateLength)
                {
                    Error(TransformDiagnosticCodes.InvalidRegex, "The pattern is longer than the configured limit.", at + ".pattern");
                }
                else if (!RegexFactory.TryCreate(pattern, Options.RegexTimeout, out regex))
                {
                    Error(TransformDiagnosticCodes.InvalidRegex, "The pattern is not a valid non-backtracking regular expression.", at + ".pattern");
                    regex = null;
                }
                else if (RegexFactory.IsTooRepetitive(pattern))
                {
                    Error(TransformDiagnosticCodes.InvalidRegex, "The pattern repeats too much to run safely.", at + ".pattern");
                    regex = null;
                }
                else if (with is not null && !IsValidReplacement(regex, with))
                {
                    Error(TransformDiagnosticCodes.InvalidRegex, "The replacement text is not valid for this pattern.", at + ".with");
                    regex = null;
                }
            }

            return path is null || regex is null || with is null ? null : new ReplaceStep(at, label, when, path, regex, with);
        }

        private AddSegmentStep? CompileAdd(JsonElement body, string at, string label, Predicate? when)
        {
            CheckProperties(body, at, ["segment", "after", "before", "fields", "when", "name"]);
            var id = RequiredString(body, "segment", at);
            if (id is not null && (!Hl7Path.IsSegmentId(id) || id == "MSH"))
            {
                Error(TransformDiagnosticCodes.InvalidPath, "segment must be a segment ID other than MSH.", at + ".segment");
                id = null;
            }

            var after = OptionalSegment(body, "after", at);
            var before = OptionalSegment(body, "before", at);
            if (after is not null && before is not null)
            {
                Error(TransformDiagnosticCodes.InvalidPropertyValue, "Use either 'after' or 'before', not both.", at);
            }

            var fields = new List<KeyValuePair<string, string>>();
            if (body.TryGetProperty("fields", out var fieldsElement))
            {
                if (fieldsElement.ValueKind != JsonValueKind.Object)
                {
                    Error(TransformDiagnosticCodes.InvalidPropertyValue, "fields must be an object of relative paths and values.", at + ".fields");
                }
                else
                {
                    foreach (var field in fieldsElement.EnumerateObject())
                    {
                        if (field.Value.ValueKind != JsonValueKind.String)
                        {
                            Error(TransformDiagnosticCodes.InvalidPropertyValue, "Field values must be strings.", at + ".fields");
                            continue;
                        }

                        if (!Hl7Path.TryParse("ZZZ-" + field.Name, out var relative, out _) || relative.HasWildcard || relative.Repetition == Hl7Path.Append)
                        {
                            Error(TransformDiagnosticCodes.InvalidPath, "A field path is not a valid relative path such as '3' or '5[2].1'.", at + ".fields");
                            continue;
                        }

                        fields.Add(new(field.Name, field.Value.GetString()!));
                    }
                }
            }

            return id is null ? null : new AddSegmentStep(at, label, when, id, after, before, fields);
        }

        private ForEachStep? CompileForEach(JsonElement body, string at, string label, Predicate? when, int depth)
        {
            CheckProperties(body, at, ["segment", "path", "steps", "when", "name"]);
            if (depth + 1 > Options.MaxNesting)
            {
                Error(TransformDiagnosticCodes.NestingTooDeep, "forEach steps are nested too deeply.", at);
                return null;
            }

            var hasSegment = body.TryGetProperty("segment", out _);
            var hasPath = body.TryGetProperty("path", out _);
            if (hasSegment == hasPath)
            {
                Error(TransformDiagnosticCodes.InvalidPropertyValue, "forEach needs exactly one of 'segment' or 'path'.", at);
                return null;
            }

            SegmentRef? segment = null;
            Hl7Path? field = null;
            if (hasSegment)
            {
                segment = RequiredSegment(body, "segment", at, allowMsh: true);
            }
            else
            {
                field = RequiredPath(body, "path", at, allowAppend: false);
                if (field is not null && (field.Repetition != Hl7Path.All || field.Component != Hl7Path.Unspecified))
                {
                    Error(TransformDiagnosticCodes.InvalidPath, "A forEach path must address every repetition of a field, e.g. 'PID-3[*]'.", at + ".path");
                    field = null;
                }
            }

            if (!body.TryGetProperty("steps", out var stepsElement))
            {
                Error(TransformDiagnosticCodes.MissingProperty, "The 'steps' property is required.", at);
                return null;
            }

            var steps = CompileSteps(stepsElement, at + ".steps", depth + 1);
            return segment is null && field is null ? null : new ForEachStep(at, label, when, segment, field, steps);
        }

        private Predicate? CompileWhen(JsonElement body, string at)
        {
            if (OptionalString(body, "when", at) is not { } text)
            {
                return null;
            }

            if (text.Length > Options.MaxPredicateLength)
            {
                Error(TransformDiagnosticCodes.InvalidPredicate, "The condition is longer than the configured limit.", at + ".when");
                return null;
            }

            var predicate = PredicateParser.TryParse(text, Options.RegexTimeout, out var error, out var code);
            if (predicate is null)
            {
                Error(code!, error!, at + ".when");
            }

            return predicate;
        }

        private Hl7Path? RequiredPath(JsonElement body, string name, string at, bool allowAppend)
        {
            var text = RequiredString(body, name, at);
            if (text is null)
            {
                return null;
            }

            var location = at + "." + name;
            if (!Hl7Path.TryParse(text, out var path, out _))
            {
                Error(TransformDiagnosticCodes.InvalidPath, "The path is not valid.", location);
                return null;
            }

            if (path.Groups.Count > 0)
            {
                Error(TransformDiagnosticCodes.InvalidPath, "Group paths need the optional typed models; transforms use segment paths.", location);
                return null;
            }

            if (!allowAppend && path.Repetition == Hl7Path.Append)
            {
                Error(TransformDiagnosticCodes.InvalidPath, "'[+]' is only allowed in paths that are written to by set, copy or move.", location);
                return null;
            }

            if (path.SegmentId == "MSH" && path.Field <= 2)
            {
                Error(TransformDiagnosticCodes.InvalidPath, "MSH-1 and MSH-2 cannot be changed by a transform.", location);
                return null;
            }

            return path;
        }

        private SegmentRef? RequiredSegment(JsonElement body, string name, string at, bool allowMsh)
        {
            var text = RequiredString(body, name, at);
            return text is null ? null : ParseSegment(text, at + "." + name, allowMsh);
        }

        private SegmentRef? OptionalSegment(JsonElement body, string name, string at)
        {
            var text = OptionalString(body, name, at);
            return text is null ? null : ParseSegment(text, at + "." + name, allowMsh: true);
        }

        private SegmentRef? ParseSegment(string text, string location, bool allowMsh)
        {
            if (!SegmentRef.TryParse(text, out var segment) || (!allowMsh && segment.SegmentId == "MSH"))
            {
                Error(TransformDiagnosticCodes.InvalidPath, allowMsh
                    ? "Expected a segment reference such as 'OBX', 'OBX[2]' or 'OBX[*]'."
                    : "Expected a segment reference other than MSH, such as 'ZPI' or 'OBX[2]'.", location);
                return null;
            }

            return segment;
        }

        private void CheckProperties(JsonElement element, string at, string[] allowed)
        {
            foreach (var property in element.EnumerateObject())
            {
                if (Array.IndexOf(allowed, property.Name) < 0)
                {
                    // The property name comes from the definition, not from a message, so it may be shown.
                    Error(TransformDiagnosticCodes.UnknownProperty, "Unknown property '" + Truncate(property.Name) + "'.", at);
                }
            }
        }

        private string? RequiredString(JsonElement element, string name, string at)
        {
            if (!element.TryGetProperty(name, out _))
            {
                Error(TransformDiagnosticCodes.MissingProperty, "The '" + name + "' property is required.", at);
                return null;
            }

            return OptionalString(element, name, at);
        }

        private string? OptionalString(JsonElement element, string name, string at)
        {
            if (!element.TryGetProperty(name, out var value))
            {
                return null;
            }

            if (value.ValueKind != JsonValueKind.String)
            {
                Error(TransformDiagnosticCodes.InvalidPropertyValue, "'" + name + "' must be a string.", at + "." + name);
                return null;
            }

            return value.GetString();
        }

        private bool? OptionalBool(JsonElement element, string name, string at)
        {
            if (!element.TryGetProperty(name, out var value))
            {
                return null;
            }

            if (value.ValueKind is not (JsonValueKind.True or JsonValueKind.False))
            {
                Error(TransformDiagnosticCodes.InvalidPropertyValue, "'" + name + "' must be true or false.", at + "." + name);
                return null;
            }

            return value.GetBoolean();
        }

        private int? PositiveInt(JsonElement element, string name, string at)
        {
            if (!element.TryGetProperty(name, out var value))
            {
                return null;
            }

            if (value.ValueKind != JsonValueKind.Number || !value.TryGetInt32(out var number) || number < 1)
            {
                Error(TransformDiagnosticCodes.InvalidPropertyValue, "'" + name + "' must be a positive whole number.", at + "." + name);
                return null;
            }

            return number;
        }

        private IReadOnlyList<string> StringArray(JsonElement element, string name, string at)
        {
            if (!element.TryGetProperty(name, out var value))
            {
                return [];
            }

            if (value.ValueKind != JsonValueKind.Array)
            {
                Error(TransformDiagnosticCodes.InvalidPropertyValue, "'" + name + "' must be an array of strings.", at + "." + name);
                return [];
            }

            var result = new List<string>();
            foreach (var item in value.EnumerateArray())
            {
                if (item.ValueKind != JsonValueKind.String || string.IsNullOrEmpty(item.GetString()))
                {
                    Error(TransformDiagnosticCodes.InvalidPropertyValue, "'" + name + "' must be an array of non-empty strings.", at + "." + name);
                    continue;
                }

                result.Add(item.GetString()!);
            }

            return result;
        }

        private void Error(string code, string message, string? location) =>
            Errors.Add(Hl7Diagnostic.Error(code, message, location));

        private static bool IsValidReplacement(System.Text.RegularExpressions.Regex regex, string with)
        {
            try
            {
                _ = regex.Replace(string.Empty, with);
                return true;
            }
            catch (ArgumentException)
            {
                return false;
            }
        }

        private static bool IsValidName(string name)
        {
            if (name.Length is 0 or > 128)
            {
                return false;
            }

            foreach (var c in name)
            {
                if (!char.IsAsciiLetterOrDigit(c) && c is not ('.' or '_' or '-'))
                {
                    return false;
                }
            }

            return true;
        }

        private static string Truncate(string text) => text.Length <= 64 ? text : text[..64];
    }
}
