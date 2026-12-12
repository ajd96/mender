namespace Mender.Hl7.V2.Transform.Tests;

public sealed class CsvValueMapTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("mender-map-").FullName;

    public void Dispose() => Directory.Delete(_root, recursive: true);

    private string Write(string content, string name = "map.csv")
    {
        var path = Path.Combine(_root, name);
        File.WriteAllText(path, content);
        return path;
    }

    [Fact]
    public void Loads_rows_after_the_header()
    {
        var map = CsvValueMap.Load("codes", Write("code,mapped\nHOSP,RX1\nNHS,NHS-ENGLAND\n")).Value!;
        Assert.Equal(2, map.Count);
        Assert.True(map.TryGetValue("HOSP", out var value));
        Assert.Equal("RX1", value);
        Assert.False(map.TryGetValue("code", out _));
        Assert.False(map.TryGetValue("hosp", out _));
        Assert.Equal("CsvValueMap codes [2 entries, load 1]", map.ToString());
    }

    [Fact]
    public void Handles_quotes_crlf_bom_blank_lines_and_other_separators()
    {
        var path = Write("﻿key;value\r\n\"A;B\";\"say \"\"hi\"\"\"\r\n\r\n\"multi\nline\";x\r\nplain;\r\n");
        var map = CsvValueMap.Load("m", path, new CsvValueMapOptions { Separator = ';' }).Value!;
        Assert.True(map.TryGetValue("A;B", out var quoted));
        Assert.Equal("say \"hi\"", quoted);
        Assert.True(map.TryGetValue("multi\nline", out _));
        Assert.True(map.TryGetValue("plain", out var empty));
        Assert.Equal(string.Empty, empty);
        Assert.Equal(3, map.Count);
    }

    [Fact]
    public void Columns_header_and_case_are_configurable()
    {
        var path = Write("x,HOSP,RX1\ny,NHS,NHS-ENGLAND\n");
        var map = CsvValueMap.Load("m", path, new CsvValueMapOptions { HasHeader = false, KeyColumn = 1, ValueColumn = 2, IgnoreCase = true }).Value!;
        Assert.True(map.TryGetValue("hosp", out var value));
        Assert.Equal("RX1", value);
        Assert.Equal(2, map.Count);
    }

    [Theory]
    [InlineData("k,v\n\"open,1\n", TransformDiagnosticCodes.ValueMapInvalid, "line 2")]
    [InlineData("k,v\n\"a\"b,1\n", TransformDiagnosticCodes.ValueMapInvalid, "line 2")]
    [InlineData("k,v\na\"b,1\n", TransformDiagnosticCodes.ValueMapInvalid, "line 2")]
    [InlineData("k,v\nonlykey\n", TransformDiagnosticCodes.ValueMapInvalid, "line 2")]
    [InlineData("k,v\nA,1\nB,2\nA,3\n", TransformDiagnosticCodes.ValueMapDuplicateKey, "line 4")]
    public void Bad_files_report_the_line_but_not_the_values(string content, string code, string location)
    {
        var result = CsvValueMap.Load("m", Write(content));
        Assert.False(result.IsSuccess);
        var diagnostic = Assert.Single(result.Diagnostics);
        Assert.Equal(code, diagnostic.Code);
        Assert.Equal(location, diagnostic.Location);
        Assert.DoesNotContain("onlykey", diagnostic.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public void Large_files_are_refused()
    {
        var result = CsvValueMap.Load("m", Write("k,v\n" + new string('a', 200) + ",1\n"), new CsvValueMapOptions { MaxFileBytes = 100 });
        Assert.Equal(TransformDiagnosticCodes.ValueMapTooLarge, Assert.Single(result.Diagnostics).Code);
    }

    [Fact]
    public void Invalid_column_options_are_api_misuse()
    {
        var path = Write("k,v\n");
        Assert.Throws<ArgumentException>(() => CsvValueMap.Load("m", path, new CsvValueMapOptions { KeyColumn = 1, ValueColumn = 1 }));
        Assert.Throws<ArgumentException>(() => CsvValueMap.Load("m", path, new CsvValueMapOptions { KeyColumn = -1 }));
    }

    [Fact]
    public void A_missing_file_is_an_io_error()
    {
        Assert.Throws<FileNotFoundException>(() => CsvValueMap.Load("m", Path.Combine(_root, "missing.csv")));
    }

    [Fact]
    public void Lookups_reload_a_changed_file_after_the_check_interval()
    {
        var clock = new ManualTimeProvider();
        var path = Write("k,v\nA,1\n");
        var map = CsvValueMap.Load("m", path, new CsvValueMapOptions { ReloadCheckInterval = TimeSpan.FromSeconds(5), TimeProvider = clock }).Value!;

        Rewrite(path, "k,v\nA,2\nB,3\n");
        Assert.True(map.TryGetValue("A", out var before));
        Assert.Equal("1", before); // not due yet

        clock.Advance(TimeSpan.FromSeconds(6));
        Assert.True(map.TryGetValue("A", out var after));
        Assert.Equal("2", after);
        Assert.True(map.TryGetValue("B", out _));
        Assert.Equal(2, map.LoadCount);
        Assert.Empty(map.LastReloadDiagnostics);
    }

    [Fact]
    public void A_broken_edit_keeps_the_previous_table_until_it_is_fixed()
    {
        var path = Write("k,v\nA,1\n");
        var map = CsvValueMap.Load("m", path, new CsvValueMapOptions { ReloadCheckInterval = TimeSpan.Zero }).Value!;

        Rewrite(path, "k,v\nA,1\nA,2\n");
        Assert.True(map.TryGetValue("A", out var kept));
        Assert.Equal("1", kept);
        Assert.Equal(TransformDiagnosticCodes.ValueMapDuplicateKey, Assert.Single(map.LastReloadDiagnostics).Code);
        Assert.Equal(1, map.LoadCount);
        Assert.False(map.Reload()); // the same broken file is not parsed again

        Rewrite(path, "k,v\nA,9\n");
        Assert.True(map.TryGetValue("A", out var fixedValue));
        Assert.Equal("9", fixedValue);
        Assert.Empty(map.LastReloadDiagnostics);
    }

    [Fact]
    public void A_deleted_file_keeps_the_previous_table()
    {
        var path = Write("k,v\nA,1\n");
        var map = CsvValueMap.Load("m", path, new CsvValueMapOptions { ReloadCheckInterval = TimeSpan.Zero }).Value!;
        File.Delete(path);
        Assert.True(map.TryGetValue("A", out _));
        Assert.Equal(TransformDiagnosticCodes.ValueMapUnreadable, Assert.Single(map.LastReloadDiagnostics).Code);
    }

    [Fact]
    public void Reloading_can_be_turned_off()
    {
        var path = Write("k,v\nA,1\n");
        var map = CsvValueMap.Load("m", path, new CsvValueMapOptions { ReloadCheckInterval = Timeout.InfiniteTimeSpan }).Value!;
        Rewrite(path, "k,v\nA,2\n");
        map.TryGetValue("A", out var value);
        Assert.Equal("1", value);
        Assert.True(map.Reload());
        map.TryGetValue("A", out value);
        Assert.Equal("2", value);
        Assert.False(map.Reload()); // unchanged
    }

    [Fact]
    public async Task Lookups_are_safe_while_the_file_reloads()
    {
        var path = Write("k,v\nA,1\n");
        var map = CsvValueMap.Load("m", path, new CsvValueMapOptions { ReloadCheckInterval = TimeSpan.Zero }).Value!;
        using var stop = new CancellationTokenSource();
        var writer = Task.Run(() =>
        {
            for (var i = 2; i < 40 && !stop.IsCancellationRequested; i++)
            {
                // Replace the file atomically, as deployment tools should.
                var temp = path + ".tmp";
                File.WriteAllText(temp, "k,v\nA," + i + "\n");
                File.SetLastWriteTimeUtc(temp, DateTime.UtcNow.AddSeconds(i));
                MoveWithRetry(temp, path);
            }
        }, TestContext.Current.CancellationToken);

        Parallel.For(0, 2000, i => Assert.True(map.TryGetValue("A", out var v) && v.Length > 0));
        await stop.CancelAsync();
        await writer;
    }

    [Fact]
    public void A_csv_map_works_in_a_transform()
    {
        var map = CsvValueMap.Load("facility-codes", Write("code,mapped\nHOSP,RX1\n")).Value!;
        var transform = TestSupport.Compile(
            TestSupport.Definition("""{"map":{"path":"PID-3[*].4.1","table":"facility-codes"}}"""),
            new TransformCompiler(valueMaps: [map]));
        using var message = TestSupport.Adt();
        transform.Apply(message, TestContext.Current.CancellationToken);
        Assert.Equal("RX1", message.Get("PID-3[1].4.1").Text);
        Assert.Equal("NHS", message.Get("PID-3[2].4.1").Text);
    }

    /// <summary>
    /// On Windows, renaming over a file that another handle has open fails with access denied even when the
    /// reader shares delete access, so writers retry briefly. A reload holds the file only while reading it.
    /// </summary>
    private static void MoveWithRetry(string source, string destination)
    {
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                File.Move(source, destination, overwrite: true);
                return;
            }
            catch (Exception ex) when (attempt < 50 && ex is UnauthorizedAccessException or IOException)
            {
                Thread.Sleep(5);
            }
        }
    }

    private static void Rewrite(string path, string content)
    {
        // Make sure the stamp changes even on file systems with coarse timestamps.
        var previous = File.GetLastWriteTimeUtc(path);
        File.WriteAllText(path, content);
        File.SetLastWriteTimeUtc(path, previous.AddSeconds(1));
    }
}
