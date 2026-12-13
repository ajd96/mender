using System.Globalization;
using System.Text.RegularExpressions;
using Mender.Hl7.V2;

namespace Mender.Hl7.CodeGen.Ir;

/// <summary>
/// Checks a Spec IR version for consistency: identifiers, duplicates, sequences, references between items,
/// repetitions, lengths and sources. Every problem is reported, with a location such as
/// <c>segments[PID].fields[3]</c>.
/// </summary>
public static partial class SpecIrValidator
{
    /// <summary>Validates one version. <paramref name="fileName"/>, when given, must be <c>&lt;version&gt;.json</c>.</summary>
    public static IReadOnlyList<Hl7Diagnostic> Validate(IrVersion version, string? fileName = null)
    {
        ArgumentNullException.ThrowIfNull(version);
        var run = new Run(version);
        run.Check(fileName);
        return run.Diagnostics;
    }

    /// <summary>True when <paramref name="diagnostics"/> holds no errors.</summary>
    public static bool IsValid(IReadOnlyList<Hl7Diagnostic> diagnostics) =>
        !diagnostics.Any(d => d.Severity == Hl7DiagnosticSeverity.Error);

    [GeneratedRegex("^[A-Z][A-Z0-9]{2}$")]
    private static partial Regex SegmentId();

    [GeneratedRegex("^([A-Z][A-Z0-9_]{1,7}|Varies)$")]
    private static partial Regex DataTypeCode();

    [GeneratedRegex("^[A-Z0-9]{3}(_[A-Z0-9]{3})?$")]
    private static partial Regex StructureId();

    [GeneratedRegex("^[A-Z][A-Z0-9_]*$")]
    private static partial Regex GroupName();

    [GeneratedRegex("^[A-Z0-9]{3}$")]
    private static partial Regex EventCode();

    [GeneratedRegex("^[0-9]{4,5}$")]
    private static partial Regex TableNumber();

    [GeneratedRegex("^[0-9]+[=#]?$")]
    private static partial Regex ConformanceLength();

    private sealed class Run(IrVersion version)
    {
        private readonly HashSet<string> _sources = new(StringComparer.Ordinal);
        private readonly Dictionary<string, IrDataType> _types = new(StringComparer.Ordinal);
        private readonly HashSet<string> _segments = new(StringComparer.Ordinal);
        private readonly HashSet<string> _structures = new(StringComparer.Ordinal);
        private readonly HashSet<string> _tables = new(StringComparer.Ordinal);

        public List<Hl7Diagnostic> Diagnostics { get; } = [];

        public void Check(string? fileName)
        {
            var hl7Version = new Hl7Version(version.Version);
            if (string.IsNullOrEmpty(version.Version) || !hl7Version.IsSupported)
            {
                Error(IrDiagnosticCodes.UnsupportedVersion, "The HL7 version must be one Mender supports, 2.1 to 2.9.1.", "version");
            }

            if (fileName is not null && !string.Equals(Path.GetFileName(fileName), version.Version + ".json", StringComparison.Ordinal))
            {
                Error(IrDiagnosticCodes.FileNameMismatch, "An IR file must be named after its version, e.g. 2.5.1.json.", "version");
            }

            CheckSources();

            // Index every definition first, so references can point forwards.
            Index(version.DataTypes, t => t.Code, "dataTypes", DataTypeCode(), t => _types[t.Code] = t);
            Index(version.Segments, s => s.Id, "segments", SegmentId(), s => _segments.Add(s.Id));
            Index(version.MessageStructures, m => m.Id, "messageStructures", StructureId(), m => _structures.Add(m.Id));
            Index(version.Tables, t => t.Number, "tables", TableNumber(), t => _tables.Add(t.Number));
            Index(version.Events, e => e.Code, "events", EventCode(), _ => { });

            foreach (var type in version.DataTypes)
            {
                CheckDataType(type);
            }

            foreach (var segment in version.Segments)
            {
                CheckSegment(segment);
            }

            foreach (var structure in version.MessageStructures)
            {
                var at = $"messageStructures[{structure.Id}]";
                CheckItem(structure, at);
                if (structure.Elements.Count == 0)
                {
                    Error(IrDiagnosticCodes.InvalidStructureElement, "A message structure needs at least one element.", at);
                }

                CheckElements(structure.Elements, at + ".elements");
            }

            foreach (var e in version.Events)
            {
                CheckEvent(e);
            }

            foreach (var table in version.Tables)
            {
                CheckTable(table);
            }

            CheckRecursion();
        }

        private void CheckSources()
        {
            if (version.Sources.Count == 0)
            {
                Error(IrDiagnosticCodes.NoSources, "The version must list the sources it was built from.", "sources");
            }

            foreach (var source in version.Sources)
            {
                if (string.IsNullOrWhiteSpace(source.Id))
                {
                    Error(IrDiagnosticCodes.MissingValue, "A source needs an id.", "sources");
                }
                else if (!_sources.Add(source.Id))
                {
                    Error(IrDiagnosticCodes.Duplicate, "Two sources have the same id.", $"sources[{source.Id}]");
                }
            }
        }

        private void Index<T>(List<T> items, Func<T, string> key, string list, Regex pattern, Action<T> add)
        {
            var seen = new HashSet<string>(StringComparer.Ordinal);
            for (var i = 0; i < items.Count; i++)
            {
                var id = key(items[i]);
                if (string.IsNullOrEmpty(id))
                {
                    Error(IrDiagnosticCodes.MissingValue, "An item needs an id.", $"{list}[#{i + 1}]");
                    continue;
                }

                if (!pattern.IsMatch(id))
                {
                    Error(IrDiagnosticCodes.InvalidIdentifier, "The id does not have the expected form.", $"{list}[{id}]");
                }

                if (!seen.Add(id))
                {
                    Error(IrDiagnosticCodes.Duplicate, "Two items have the same id.", $"{list}[{id}]");
                    continue;
                }

                add(items[i]);
            }
        }

        private void CheckItem(IrItem item, string at)
        {
            if (string.IsNullOrWhiteSpace(item.LineageKey))
            {
                Error(IrDiagnosticCodes.MissingValue, "Every item needs a lineage key.", at + ".lineageKey");
            }

            if (item.Sources.Count == 0)
            {
                Error(IrDiagnosticCodes.MissingValue, "Every item must cite at least one source.", at + ".sources");
            }

            foreach (var source in item.Sources)
            {
                if (!_sources.Contains(source))
                {
                    Error(IrDiagnosticCodes.UnknownSource, "The item cites a source the version does not list.", at + ".sources");
                }
            }
        }

        private void CheckName(string name, string at)
        {
            if (string.IsNullOrWhiteSpace(name))
            {
                Error(IrDiagnosticCodes.MissingValue, "A name is required.", at + ".name");
            }
        }

        private void CheckDataType(IrDataType type)
        {
            var at = $"dataTypes[{type.Code}]";
            CheckItem(type, at);
            CheckName(type.Name, at);
            CheckPositiveLength(type.MaxLength, at + ".maxLength");
            if (type.Kind == IrDataTypeKind.Primitive && type.Components.Count > 0)
            {
                Error(IrDiagnosticCodes.InvalidDataTypeShape, "A primitive data type cannot have components.", at);
            }
            else if (type.Kind == IrDataTypeKind.Composite && type.Components.Count == 0)
            {
                Error(IrDiagnosticCodes.InvalidDataTypeShape, "A composite data type needs components.", at);
            }

            CheckSequence(type.Components.Select(c => c.Position).ToList(), at + ".components");
            foreach (var component in type.Components)
            {
                var cat = $"{at}.components[{component.Position}]";
                CheckItem(component, cat);
                CheckName(component.Name, cat);
                CheckTypeRef(component.DataType, component.Usage, cat);
                CheckPositiveLength(component.Length, cat + ".length");
                CheckConformanceLength(component.ConformanceLength, cat);
                CheckTableRef(component.Table, cat);
            }
        }

        private void CheckSegment(IrSegment segment)
        {
            var at = $"segments[{segment.Id}]";
            CheckItem(segment, at);
            CheckName(segment.Name, at);
            CheckSequence(segment.Fields.Select(f => f.Seq).ToList(), at + ".fields");
            foreach (var field in segment.Fields)
            {
                var fat = $"{at}.fields[{field.Seq}]";
                CheckItem(field, fat);
                CheckName(field.Name, fat);
                CheckTypeRef(field.DataType, field.Usage, fat);
                CheckPositiveLength(field.Length, fat + ".length");
                CheckConformanceLength(field.ConformanceLength, fat);
                CheckTableRef(field.Table, fat);
                if (field.MaxRepetitions == 0 || field.MaxRepetitions < IrField.Unbounded)
                {
                    Error(IrDiagnosticCodes.InvalidRepetitions, "maxRepetitions must be 1 or more, or -1 for unbounded.", fat + ".maxRepetitions");
                }
            }
        }

        private void CheckElements(List<IrStructureElement> elements, string at)
        {
            for (var i = 0; i < elements.Count; i++)
            {
                var element = elements[i];
                var eat = $"{at}[{i + 1}]";
                if (element.Kind == IrElementKind.Segment)
                {
                    if (element.Children.Count > 0)
                    {
                        Error(IrDiagnosticCodes.InvalidStructureElement, "A segment element cannot have children.", eat);
                    }

                    if (!_segments.Contains(element.Name))
                    {
                        Error(IrDiagnosticCodes.UnknownSegment, "The structure names a segment the version does not define.", eat);
                    }

                    continue;
                }

                if (!GroupName().IsMatch(element.Name))
                {
                    Error(IrDiagnosticCodes.InvalidIdentifier, "A group name must be upper-case letters, digits and underscores.", eat);
                }

                if (element.Children.Count == 0)
                {
                    Error(IrDiagnosticCodes.InvalidStructureElement, "A group needs at least one element.", eat);
                }

                CheckElements(element.Children, eat + ".children");
            }
        }

        private void CheckEvent(IrEvent e)
        {
            var at = $"events[{e.Code}]";
            CheckItem(e, at);
            if (e.Messages.Count == 0)
            {
                Error(IrDiagnosticCodes.MissingValue, "An event needs at least one message.", at + ".messages");
            }

            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (var message in e.Messages)
            {
                var mat = $"{at}.messages[{message.MessageType}]";
                if (!StructureId().IsMatch(message.MessageType) || message.MessageType.Length != 3)
                {
                    Error(IrDiagnosticCodes.InvalidIdentifier, "A message type is three upper-case letters or digits.", mat);
                }

                if (!seen.Add(message.MessageType))
                {
                    Error(IrDiagnosticCodes.Duplicate, "An event lists the same message type twice.", mat);
                }

                if (!_structures.Contains(message.Structure))
                {
                    Error(IrDiagnosticCodes.UnknownStructure, "The event names a structure the version does not define.", mat + ".structure");
                }

                if (message.AckStructure is { } ack && !_structures.Contains(ack))
                {
                    Error(IrDiagnosticCodes.UnknownStructure, "The event names an ACK structure the version does not define.", mat + ".ackStructure");
                }
            }
        }

        private void CheckTable(IrTable table)
        {
            var at = $"tables[{table.Number}]";
            CheckItem(table, at);
            CheckName(table.Name, at);
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (var value in table.Values)
            {
                if (string.IsNullOrEmpty(value.Code))
                {
                    Error(IrDiagnosticCodes.MissingValue, "A table value needs a code.", at + ".values");
                }
                else if (!seen.Add(value.Code))
                {
                    Error(IrDiagnosticCodes.Duplicate, "Two values of a table have the same code.", $"{at}.values[{value.Code}]");
                }
            }
        }

        private void CheckSequence(List<int> positions, string at)
        {
            var sorted = positions.Order().ToList();
            for (var i = 0; i < sorted.Count; i++)
            {
                if (sorted[i] != i + 1)
                {
                    var code = i > 0 && sorted[i] == sorted[i - 1] ? IrDiagnosticCodes.Duplicate : IrDiagnosticCodes.InvalidSequence;
                    Error(code, "Positions must run 1, 2, 3 and so on, with no gaps or repeats.", at);
                    return;
                }
            }
        }

        private void CheckTypeRef(string? code, IrUsage usage, string at)
        {
            if (string.IsNullOrEmpty(code))
            {
                if (usage != IrUsage.W)
                {
                    Error(IrDiagnosticCodes.MissingValue, "A data type is required unless the element is withdrawn.", at + ".dataType");
                }
            }
            else if (!_types.ContainsKey(code))
            {
                Error(IrDiagnosticCodes.UnknownDataType, "The data type is not defined in this version.", at + ".dataType");
            }
        }

        private void CheckTableRef(string? number, string at)
        {
            if (number is null)
            {
                return;
            }

            if (!TableNumber().IsMatch(number))
            {
                Error(IrDiagnosticCodes.InvalidIdentifier, "A table number is four or five digits.", at + ".table");
            }
            else if (!_tables.Contains(number))
            {
                Diagnostics.Add(Hl7Diagnostic.Warning(IrDiagnosticCodes.UnknownTable, "The table is not defined in this version.", at + ".table"));
            }
        }

        private void CheckPositiveLength(int? length, string at)
        {
            if (length is <= 0)
            {
                Error(IrDiagnosticCodes.InvalidLength, "A length must be positive.", at);
            }
        }

        private void CheckConformanceLength(string? length, string at)
        {
            if (length is not null && !ConformanceLength().IsMatch(length))
            {
                Error(IrDiagnosticCodes.InvalidLength, "A conformance length is a number with an optional = or #.", at + ".conformanceLength");
            }
        }

        /// <summary>Finds composite types that contain themselves.</summary>
        private void CheckRecursion()
        {
            var state = new Dictionary<string, int>(StringComparer.Ordinal); // 1 visiting, 2 done
            foreach (var code in _types.Keys.Order(StringComparer.Ordinal))
            {
                Visit(code);
            }

            void Visit(string code)
            {
                if (state.TryGetValue(code, out var s))
                {
                    if (s == 1)
                    {
                        Diagnostics.Add(Hl7Diagnostic.Warning(IrDiagnosticCodes.RecursiveDataType, "The composite data type contains itself.", $"dataTypes[{code}]"));
                    }

                    return;
                }

                state[code] = 1;
                foreach (var component in _types[code].Components)
                {
                    if (component.DataType is not null && _types.ContainsKey(component.DataType))
                    {
                        Visit(component.DataType);
                    }
                }

                state[code] = 2;
            }
        }

        private void Error(string code, string message, string location) =>
            Diagnostics.Add(Hl7Diagnostic.Error(code, message, location));
    }
}
