namespace Mender.Hl7.V2.Internal;

/// <summary>
/// Edited fields of one segment, kept sorted by field number. Most segments carry one or two edited
/// fields, so two small arrays beat a tree map on both time and allocations.
/// </summary>
internal sealed class FieldOverlay
{
    private int[] _keys = new int[2];
    private FieldNode[] _values = new FieldNode[2];

    public int Count { get; private set; }

    public FieldNode this[int field]
    {
        set
        {
            var i = Array.BinarySearch(_keys, 0, Count, field);
            if (i >= 0)
            {
                _values[i] = value;
                return;
            }

            i = ~i;
            if (Count == _keys.Length)
            {
                Array.Resize(ref _keys, Count * 2);
                Array.Resize(ref _values, Count * 2);
            }

            Array.Copy(_keys, i, _keys, i + 1, Count - i);
            Array.Copy(_values, i, _values, i + 1, Count - i);
            _keys[i] = field;
            _values[i] = value;
            Count++;
        }
    }

    public bool ContainsKey(int field) => Array.BinarySearch(_keys, 0, Count, field) >= 0;

    public bool TryGetValue(int field, [System.Diagnostics.CodeAnalysis.MaybeNullWhen(false)] out FieldNode value)
    {
        var i = Array.BinarySearch(_keys, 0, Count, field);
        if (i >= 0)
        {
            value = _values[i];
            return true;
        }

        value = null;
        return false;
    }

    public Enumerator GetEnumerator() => new(this);

    /// <summary>Enumerates (field, node) pairs in field order.</summary>
    public struct Enumerator(FieldOverlay overlay)
    {
        private int _index = -1;

        public readonly KeyValuePair<int, FieldNode> Current => new(overlay._keys[_index], overlay._values[_index]);

        public bool MoveNext() => ++_index < overlay.Count;
    }
}
