using Mender.Hl7.CodeGen.Ir;

namespace Mender.Hl7.CodeGen.Tests;

/// <summary>A small, hand-written IR version: enough of v2.5.1 to exercise every part of the format.</summary>
internal static class Samples
{
    private static List<string> Db => ["v2db"];

    public static IrVersion V251() => new()
    {
        Version = "2.5.1",
        Sources =
        [
            new IrSource { Id = "v2xml", Release = "2.5.1", Checksum = "sha256:0000" },
            new IrSource { Id = "v2db", Release = "test fixture" },
        ],
        DataTypes =
        [
            Primitive("ST", "String Data"),
            Primitive("ID", "Coded Value for HL7 Tables"),
            Primitive("IS", "Coded Value for User-Defined Tables"),
            Primitive("SI", "Sequence ID"),
            Primitive("DTM", "Date/Time") with { MaxLength = 24 },
            new IrDataType
            {
                Code = "HD", Name = "Hierarchic Designator", Kind = IrDataTypeKind.Composite, Sources = Db, LineageKey = "HD",
                Components =
                [
                    Component(1, "Namespace ID", "IS", table: "0300"),
                    Component(2, "Universal ID", "ST"),
                    Component(3, "Universal ID Type", "ID", table: "0301"),
                ],
            },
            new IrDataType
            {
                Code = "CX", Name = "Extended Composite ID with Check Digit", Kind = IrDataTypeKind.Composite, Sources = Db, LineageKey = "CX",
                Components =
                [
                    Component(1, "ID Number", "ST", IrUsage.R),
                    Component(4, "Assigning Authority", "HD"),
                    Component(2, "Check Digit", "ST"),
                    Component(3, "Check Digit Scheme", "ID", table: "0061"),
                ],
            },
        ],
        Segments =
        [
            new IrSegment
            {
                Id = "PID", Name = "Patient Identification", Sources = ["v2db", "v2xml"], LineageKey = "PID",
                Fields =
                [
                    Field(1, "Set ID - PID", "SI"),
                    Field(3, "Patient Identifier List", "CX", IrUsage.R, IrField.Unbounded, dataElement: "00106"),
                    Field(2, "Patient ID", "CX", IrUsage.B),
                    Field(8, "Administrative Sex", "IS", table: "0001"),
                    Field(4, "Alternate Patient ID - PID", "CX", IrUsage.B, IrField.Unbounded),
                    Field(5, "Patient Name", "ST", IrUsage.R, IrField.Unbounded),
                    Field(6, "Mother's Maiden Name", "ST", maxRepetitions: IrField.Unbounded),
                    Field(7, "Date/Time of Birth", "DTM"),
                ],
            },
            new IrSegment
            {
                Id = "MSH", Name = "Message Header", Sources = Db, LineageKey = "MSH",
                Fields = [Field(1, "Field Separator", "ST", IrUsage.R), Field(2, "Encoding Characters", "ST", IrUsage.R)],
            },
            new IrSegment { Id = "EVN", Name = "Event Type", Sources = Db, LineageKey = "EVN", Fields = [Field(1, "Event Type Code", "ID", IrUsage.B)] },
            new IrSegment { Id = "NK1", Name = "Next of Kin / Associated Parties", Sources = Db, LineageKey = "NK1", Fields = [Field(1, "Set ID - NK1", "SI", IrUsage.R)] },
        ],
        MessageStructures =
        [
            new IrMessageStructure
            {
                Id = "ADT_A01", Sources = Db, LineageKey = "ADT_A01",
                Elements =
                [
                    Segment("MSH"),
                    Segment("EVN"),
                    Segment("PID"),
                    Segment("NK1", optional: true, repeating: true),
                    new IrStructureElement
                    {
                        Kind = IrElementKind.Group, Name = "PROCEDURE", Optional = true, Repeating = true,
                        Children = [Segment("NK1")],
                    },
                ],
            },
            new IrMessageStructure { Id = "ACK", Sources = Db, LineageKey = "ACK", Elements = [Segment("MSH")] },
        ],
        Events =
        [
            new IrEvent
            {
                Code = "A01", Description = "Admit/visit notification", Sources = Db, LineageKey = "A01",
                Messages = [new IrEventMessage { MessageType = "ADT", Structure = "ADT_A01", AckStructure = "ACK" }],
            },
        ],
        Tables =
        [
            new IrTable
            {
                Number = "0001", Name = "Administrative Sex", Type = IrTableType.User, Sources = Db, LineageKey = "0001",
                Values = [new IrTableValue { Code = "U", Display = "Unknown" }, new IrTableValue { Code = "F", Display = "Female" }, new IrTableValue { Code = "M", Display = "Male" }],
            },
            new IrTable { Number = "0061", Name = "Check Digit Scheme", Type = IrTableType.Hl7, Sources = Db, LineageKey = "0061", Values = [new IrTableValue { Code = "M10", Display = "Mod 10 algorithm" }] },
            new IrTable { Number = "0300", Name = "Namespace ID", Type = IrTableType.User, Sources = Db, LineageKey = "0300" },
            new IrTable { Number = "0301", Name = "Universal ID Type", Type = IrTableType.Hl7, Sources = Db, LineageKey = "0301", Values = [new IrTableValue { Code = "ISO" }, new IrTableValue { Code = "DNS", Deprecated = true }] },
        ],
    };

    private static IrDataType Primitive(string code, string name) =>
        new() { Code = code, Name = name, Kind = IrDataTypeKind.Primitive, Sources = Db, LineageKey = code };

    private static IrComponent Component(int position, string name, string type, IrUsage usage = IrUsage.O, string? table = null) =>
        new() { Position = position, Name = name, DataType = type, Usage = usage, Table = table, Sources = Db, LineageKey = "c" + position };

    private static IrField Field(int seq, string name, string type, IrUsage usage = IrUsage.O, int maxRepetitions = 1, string? table = null, string? dataElement = null) =>
        new()
        {
            Seq = seq, Name = name, DataType = type, Usage = usage, MaxRepetitions = maxRepetitions, Table = table,
            DataElementId = dataElement, Length = 250, ConformanceLength = seq == 5 ? "250#" : null,
            Sources = ["v2xml", "v2db", "v2db"], LineageKey = dataElement ?? "f" + seq,
        };

    private static IrStructureElement Segment(string id, bool optional = false, bool repeating = false) =>
        new() { Kind = IrElementKind.Segment, Name = id, Optional = optional, Repeating = repeating };
}
