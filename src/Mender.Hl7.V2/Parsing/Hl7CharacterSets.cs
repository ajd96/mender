using System.Text;

namespace Mender.Hl7.V2;

/// <summary>
/// Maps MSH-18 character set names (HL7 table 0211) to .NET encodings.
/// </summary>
/// <remarks>
/// Legacy code pages (ISO 8859-2 and later, Big5, GB 18030, Shift-JIS and others) need the host
/// to register <c>CodePagesEncodingProvider</c> once at start-up:
/// <c>Encoding.RegisterProvider(CodePagesEncodingProvider.Instance)</c>.
/// ASCII, ISO 8859-1, UTF-8, UTF-16 and UTF-32 work without it.
/// </remarks>
public static class Hl7CharacterSets
{
    private static readonly Dictionary<string, string> s_names = new(StringComparer.OrdinalIgnoreCase)
    {
        ["ASCII"] = "us-ascii",
        ["ISO IR6"] = "us-ascii",
        ["8859/1"] = "iso-8859-1",
        ["ISO IR100"] = "iso-8859-1",
        ["8859/2"] = "iso-8859-2",
        ["ISO IR101"] = "iso-8859-2",
        ["8859/3"] = "iso-8859-3",
        ["ISO IR109"] = "iso-8859-3",
        ["8859/4"] = "iso-8859-4",
        ["ISO IR110"] = "iso-8859-4",
        ["8859/5"] = "iso-8859-5",
        ["ISO IR144"] = "iso-8859-5",
        ["8859/6"] = "iso-8859-6",
        ["ISO IR127"] = "iso-8859-6",
        ["8859/7"] = "iso-8859-7",
        ["ISO IR126"] = "iso-8859-7",
        ["8859/8"] = "iso-8859-8",
        ["ISO IR138"] = "iso-8859-8",
        ["8859/9"] = "iso-8859-9",
        ["ISO IR148"] = "iso-8859-9",
        ["8859/15"] = "iso-8859-15",
        ["UNICODE UTF-8"] = "utf-8",
        ["ISO IR192"] = "utf-8",
        ["UNICODE"] = "utf-8",
        ["UNICODE UTF-16"] = "utf-16",
        ["UNICODE UTF-32"] = "utf-32",
        ["BIG-5"] = "big5",
        ["GB 18030-2000"] = "gb18030",
        ["CNS 11643-1992"] = "x-cp20000",
        ["KS X 1001"] = "ks_c_5601-1987",
        ["ISO IR149"] = "ks_c_5601-1987",
        ["JAS2020"] = "shift_jis",
        ["JIS X 0202"] = "iso-2022-jp",
        ["ISO IR14"] = "shift_jis",
        ["ISO IR87"] = "iso-2022-jp",
        ["ISO IR159"] = "iso-2022-jp",
    };

    /// <summary>Gets the encoding for an MSH-18 value. Returns false for empty or unknown names.</summary>
    public static bool TryGetEncoding(string? msh18, out Encoding encoding)
    {
        encoding = Encoding.UTF8;
        if (string.IsNullOrWhiteSpace(msh18))
        {
            return false;
        }

        var name = msh18.Trim();
        if (!s_names.TryGetValue(name, out var webName))
        {
            webName = name;
        }

        try
        {
            encoding = webName switch
            {
                "utf-8" => new UTF8Encoding(encoderShouldEmitUTF8Identifier: false),
                "us-ascii" => Encoding.ASCII,
                "iso-8859-1" => Encoding.Latin1,
                _ => Encoding.GetEncoding(webName),
            };
            return true;
        }
        catch (ArgumentException)
        {
            return false;
        }
        catch (NotSupportedException)
        {
            return false;
        }
    }

    /// <summary>Gets the encoding named by a message's MSH-18, or null.</summary>
    public static Encoding? ResolveForMessage(IReadOnlyHl7Message message)
    {
        ArgumentNullException.ThrowIfNull(message);
        var msh18 = message.Get(Hl7Message.MshPaths.CharacterSet).Text;
        return TryGetEncoding(msh18, out var e) ? e : null;
    }

    /// <summary>
    /// Reads MSH-18 from raw bytes without decoding the whole message. The MSH segment is ASCII up to MSH-18
    /// for every character set except UTF-16 and UTF-32, which are detected by their byte-order mark.
    /// </summary>
    public static string? ReadMsh18(ReadOnlySpan<byte> bytes)
    {
        var start = bytes.IndexOf("MSH"u8);
        if (start < 0 || start + 4 > bytes.Length)
        {
            return null;
        }

        var segment = bytes[start..];
        var end = segment.IndexOfAny((byte)'\r', (byte)'\n');
        if (end >= 0)
        {
            segment = segment[..end];
        }

        // "MSH" followed by a line end, or nothing, has no field separator to read.
        if (segment.Length < 4)
        {
            return null;
        }

        var separator = segment[3];
        var componentSeparator = segment.Length > 4 ? segment[4] : (byte)'^';
        var repetitionSeparator = segment.Length > 5 ? segment[5] : (byte)'~';
        var item = 0;
        var itemStart = 0;
        for (var i = 0; i <= segment.Length; i++)
        {
            if (i == segment.Length || segment[i] == separator)
            {
                // Item 17 is MSH-18 (item 1 is MSH-2).
                if (item == 17)
                {
                    var field = segment[itemStart..i];
                    var componentEnd = field.IndexOfAny(componentSeparator, repetitionSeparator);
                    if (componentEnd >= 0)
                    {
                        field = field[..componentEnd];
                    }

                    return Encoding.ASCII.GetString(field).Trim();
                }

                item++;
                itemStart = i + 1;
            }
        }

        return null;
    }
}
