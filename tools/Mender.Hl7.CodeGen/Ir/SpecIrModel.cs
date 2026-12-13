using System.Text.Json.Serialization;

namespace Mender.Hl7.CodeGen.Ir;

/// <summary>
/// One HL7 v2 version of the Spec IR: everything the generators need, merged from the specification
/// sources (ADR-004). Stored as <c>spec-ir/&lt;version&gt;.json</c>, one file per version.
/// </summary>
public sealed record IrVersion
{
    /// <summary>The current IR file format. Readers refuse other values.</summary>
    public const int CurrentSchemaVersion = 1;

    /// <summary>The IR file format version.</summary>
    public int SchemaVersion { get; init; } = CurrentSchemaVersion;

    /// <summary>The HL7 version, e.g. <c>2.5.1</c>.</summary>
    public string Version { get; init; } = string.Empty;

    /// <summary>The source files this version was built from, with checksums.</summary>
    public List<IrSource> Sources { get; init; } = [];

    /// <summary>Data types, primitive and composite.</summary>
    public List<IrDataType> DataTypes { get; init; } = [];

    /// <summary>Segment definitions.</summary>
    public List<IrSegment> Segments { get; init; } = [];

    /// <summary>Message structures (abstract message syntax), with their groups.</summary>
    public List<IrMessageStructure> MessageStructures { get; init; } = [];

    /// <summary>Trigger events and the structures they use.</summary>
    public List<IrEvent> Events { get; init; } = [];

    /// <summary>Code tables.</summary>
    public List<IrTable> Tables { get; init; } = [];
}

/// <summary>A specification source used to build a version.</summary>
public sealed record IrSource
{
    /// <summary>Short id that items cite, e.g. <c>v2db</c>, <c>v2xml</c>, <c>v2plus</c> or <c>tho</c>.</summary>
    public string Id { get; init; } = string.Empty;

    /// <summary>Release or edition, e.g. <c>2019 errata</c>.</summary>
    public string? Release { get; init; }

    /// <summary>SHA-256 of the source file or files, as recorded in <c>spec-sources/checksums.txt</c>.</summary>
    public string? Checksum { get; init; }
}

/// <summary>Fields every IR item carries.</summary>
public abstract record IrItem
{
    /// <summary>Ids of the <see cref="IrSource"/> entries this item came from.</summary>
    public List<string> Sources { get; init; } = [];

    /// <summary>
    /// A key that identifies the same item across versions, for <c>Model.Common</c>: the data element id
    /// where there is one, otherwise position and name.
    /// </summary>
    public string LineageKey { get; init; } = string.Empty;
}

/// <summary>Whether a data type has components.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<IrDataTypeKind>))]
public enum IrDataTypeKind
{
    /// <summary>A single value, e.g. <c>ST</c>.</summary>
    Primitive = 0,

    /// <summary>A value made of components, e.g. <c>CX</c>.</summary>
    Composite = 1,
}

/// <summary>Optionality (usage) codes.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<IrUsage>))]
public enum IrUsage
{
    /// <summary>Required.</summary>
    R = 0,

    /// <summary>Required but may be empty.</summary>
    RE = 1,

    /// <summary>Optional.</summary>
    O = 2,

    /// <summary>Conditional.</summary>
    C = 3,

    /// <summary>Conditional but may be empty.</summary>
    CE = 4,

    /// <summary>Not supported.</summary>
    X = 5,

    /// <summary>Kept for backward compatibility.</summary>
    B = 6,

    /// <summary>Withdrawn.</summary>
    W = 7,
}

/// <summary>A data type.</summary>
public sealed record IrDataType : IrItem
{
    /// <summary>The code, e.g. <c>CX</c>.</summary>
    public string Code { get; init; } = string.Empty;

    /// <summary>The name, e.g. <c>Extended Composite ID with Check Digit</c>.</summary>
    public string Name { get; init; } = string.Empty;

    /// <summary>Primitive or composite.</summary>
    public IrDataTypeKind Kind { get; init; }

    /// <summary>Maximum length, where the version defines one.</summary>
    public int? MaxLength { get; init; }

    /// <summary>The components of a composite type, in order. Empty for a primitive.</summary>
    public List<IrComponent> Components { get; init; } = [];
}

/// <summary>A component of a composite data type.</summary>
public sealed record IrComponent : IrItem
{
    /// <summary>1-based position.</summary>
    public int Position { get; init; }

    /// <summary>The name.</summary>
    public string Name { get; init; } = string.Empty;

    /// <summary>The component's data type code. Null only for a withdrawn component (usage <see cref="IrUsage.W"/>) that has none.</summary>
    public string? DataType { get; init; }

    /// <summary>Optionality.</summary>
    public IrUsage Usage { get; init; } = IrUsage.O;

    /// <summary>Maximum length.</summary>
    public int? Length { get; init; }

    /// <summary>Conformance length, e.g. <c>20=</c> or <c>20#</c> (v2.7 and later).</summary>
    public string? ConformanceLength { get; init; }

    /// <summary>The table bound to the component, e.g. <c>0203</c>.</summary>
    public string? Table { get; init; }
}

/// <summary>A segment definition.</summary>
public sealed record IrSegment : IrItem
{
    /// <summary>The segment id, e.g. <c>PID</c>.</summary>
    public string Id { get; init; } = string.Empty;

    /// <summary>The name, e.g. <c>Patient Identification</c>.</summary>
    public string Name { get; init; } = string.Empty;

    /// <summary>The fields, in sequence.</summary>
    public List<IrField> Fields { get; init; } = [];
}

/// <summary>A field of a segment.</summary>
public sealed record IrField : IrItem
{
    /// <summary>The value of <see cref="MaxRepetitions"/> for a field with no repetition limit.</summary>
    public const int Unbounded = -1;

    /// <summary>1-based sequence, e.g. 3 for PID-3.</summary>
    public int Seq { get; init; }

    /// <summary>The name.</summary>
    public string Name { get; init; } = string.Empty;

    /// <summary>The field's data type code. Null only for a withdrawn field (usage <see cref="IrUsage.W"/>) that has none.</summary>
    public string? DataType { get; init; }

    /// <summary>Optionality.</summary>
    public IrUsage Usage { get; init; } = IrUsage.O;

    /// <summary>Most repetitions: 1 for a non-repeating field, or <see cref="Unbounded"/>.</summary>
    public int MaxRepetitions { get; init; } = 1;

    /// <summary>Maximum length.</summary>
    public int? Length { get; init; }

    /// <summary>Conformance length, e.g. <c>20=</c> or <c>20#</c> (v2.7 and later).</summary>
    public string? ConformanceLength { get; init; }

    /// <summary>The table bound to the field, e.g. <c>0001</c>.</summary>
    public string? Table { get; init; }

    /// <summary>The HL7 data element id, where the source has one.</summary>
    public string? DataElementId { get; init; }
}

/// <summary>Whether a structure element is a segment or a group.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<IrElementKind>))]
public enum IrElementKind
{
    /// <summary>A segment reference.</summary>
    Segment = 0,

    /// <summary>A named group of elements.</summary>
    Group = 1,
}

/// <summary>A message structure, e.g. <c>ADT_A01</c>.</summary>
public sealed record IrMessageStructure : IrItem
{
    /// <summary>The structure id, e.g. <c>ADT_A01</c>.</summary>
    public string Id { get; init; } = string.Empty;

    /// <summary>The top-level elements, in order.</summary>
    public List<IrStructureElement> Elements { get; init; } = [];
}

/// <summary>A segment or group inside a message structure. Order is significant.</summary>
public sealed record IrStructureElement
{
    /// <summary>Segment or group.</summary>
    public IrElementKind Kind { get; init; }

    /// <summary>For a segment: its id, e.g. <c>PID</c>. For a group: its name, e.g. <c>PROCEDURE</c>.</summary>
    public string Name { get; init; } = string.Empty;

    /// <summary>True when the element may be absent.</summary>
    public bool Optional { get; init; }

    /// <summary>True when the element may repeat.</summary>
    public bool Repeating { get; init; }

    /// <summary>A group's elements, in order. Empty for a segment.</summary>
    public List<IrStructureElement> Children { get; init; } = [];
}

/// <summary>A trigger event, e.g. <c>A01</c>.</summary>
public sealed record IrEvent : IrItem
{
    /// <summary>The event code, e.g. <c>A01</c>.</summary>
    public string Code { get; init; } = string.Empty;

    /// <summary>A short description.</summary>
    public string? Description { get; init; }

    /// <summary>The messages that use the event.</summary>
    public List<IrEventMessage> Messages { get; init; } = [];
}

/// <summary>A message type and trigger event combination and its structure.</summary>
public sealed record IrEventMessage
{
    /// <summary>The message type, e.g. <c>ADT</c>.</summary>
    public string MessageType { get; init; } = string.Empty;

    /// <summary>The structure id, e.g. <c>ADT_A01</c>.</summary>
    public string Structure { get; init; } = string.Empty;

    /// <summary>The structure of the acknowledgement, e.g. <c>ACK</c>, where the source names one.</summary>
    public string? AckStructure { get; init; }
}

/// <summary>Who maintains a table's values.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<IrTableType>))]
public enum IrTableType
{
    /// <summary>Values defined by HL7.</summary>
    Hl7 = 0,

    /// <summary>Values defined locally; HL7 may suggest some.</summary>
    User = 1,

    /// <summary>Values from an external code system.</summary>
    External = 2,
}

/// <summary>A code table, e.g. <c>0001</c> (administrative sex).</summary>
public sealed record IrTable : IrItem
{
    /// <summary>The table number, four or five digits, e.g. <c>0001</c>.</summary>
    public string Number { get; init; } = string.Empty;

    /// <summary>The name.</summary>
    public string Name { get; init; } = string.Empty;

    /// <summary>Who maintains the values.</summary>
    public IrTableType Type { get; init; }

    /// <summary>The values.</summary>
    public List<IrTableValue> Values { get; init; } = [];
}

/// <summary>One value of a code table.</summary>
public sealed record IrTableValue
{
    /// <summary>The code.</summary>
    public string Code { get; init; } = string.Empty;

    /// <summary>The display text.</summary>
    public string? Display { get; init; }

    /// <summary>True when the value is deprecated in this version.</summary>
    public bool Deprecated { get; init; }
}
