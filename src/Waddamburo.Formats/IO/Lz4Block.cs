using System.Runtime.CompilerServices;

namespace Waddamburo.Formats.IO;

/// <summary>
/// The LZ4 block format (raw blocks, no frame around them): quick to unpack, which is what slow disks need. Packing
/// searches long, as it is done once, on a PC.
/// </summary>
public static unsafe class Lz4Block
{
    private const int MinMatch = 4, LastLiterals = 5, MatchMargin = 12, MaxOffset = 65535, HashBits = 16;

    /// <summary>The bytes packed, or null when that does not make them fewer.</summary>
    public static byte[]? Pack(ReadOnlySpan<byte> data, int depth = 256)
    {
        if (data.Length <= MatchMargin)
            return null;
        var output = new byte[data.Length - 1];
        var heads = new int[1 << HashBits];
        var chain = new int[MaxOffset + 1];
        Array.Fill(heads, -1);
        int anchor = 0, written = 0, hashed = 0;
        var end = data.Length - MatchMargin; // a match starts no later, and ends before the last literals
        fixed (byte* source = data)
        fixed (byte* target = output)
        {
            for (var at = 0; at <= end;)
            {
                var (length, offset) = longest(source, at, data.Length - LastLiterals, heads, chain, ref hashed, depth);
                if (length < MinMatch)
                {
                    at++;
                    continue;
                }
                // A longer match a byte on is worth the literal.
                while (at < end && longest(source, at + 1, data.Length - LastLiterals, heads, chain, ref hashed, depth) is var next
                    && next.Length > length + 1)
                {
                    at++;
                    (length, offset) = next;
                }
                if (!sequence(source + anchor, at - anchor, length, offset, target, output.Length, ref written))
                    return null;
                at += length;
                anchor = at;
            }
            return sequence(source + anchor, data.Length - anchor, 0, 0, target, output.Length, ref written) ? output[..written] : null;
        }
    }

    private static (int Length, int Offset) longest(byte* source, int at, int limit, int[] heads, int[] chain, ref int hashed, int depth)
    {
        for (; hashed < at; hashed++)
        {
            ref var head = ref heads[hash(source + hashed)];
            chain[hashed & MaxOffset] = head;
            head = hashed;
        }
        int best = 0, offset = 0;
        for (var from = heads[hash(source + at)]; from >= 0 && at - from <= MaxOffset && depth-- > 0; from = chain[from & MaxOffset])
        {
            if (best > 0 && (at + best >= limit || source[from + best] != source[at + best]))
                continue;
            var length = 0;
            while (at + length < limit && source[from + length] == source[at + length])
                length++;
            if (length > best)
                (best, offset) = (length, at - from);
        }
        return (best, offset);
    }

    private static uint hash(byte* at) => Unsafe.ReadUnaligned<uint>(at) * 2654435761u >> (32 - HashBits);

    // Literals, then a match (none at the block's end).
    private static bool sequence(byte* literals, int count, int length, int offset, byte* target, int capacity, ref int written)
    {
        if (written + count + count / 255 + length / 255 + 8 > capacity)
            return false;
        var token = target + written++;
        *token = (byte)(Math.Min(count, 15) << 4);
        extend(count, target, ref written);
        Buffer.MemoryCopy(literals, target + written, capacity - written, count);
        written += count;
        if (length == 0)
            return true;
        target[written++] = (byte)offset;
        target[written++] = (byte)(offset >> 8);
        *token |= (byte)Math.Min(length - MinMatch, 15);
        extend(length - MinMatch, target, ref written);
        return true;
    }

    private static void extend(int length, byte* target, ref int written)
    {
        if (length < 15)
            return;
        for (length -= 15; length >= 255; length -= 255)
            target[written++] = 255;
        target[written++] = (byte)length;
    }

    /// <summary>Unpacks a block into exactly <paramref name="target"/>; false when it is damaged or of another size.</summary>
    public static bool TryUnpack(ReadOnlySpan<byte> packed, Span<byte> target)
    {
        fixed (byte* source = packed)
        fixed (byte* first = target)
        {
            byte* from = source, fromEnd = source + packed.Length, to = first, toEnd = first + target.Length;
            while (from < fromEnd)
            {
                int token = *from++, count = token >> 4;
                if (count == 15 && !more(ref from, fromEnd, ref count) || count > fromEnd - from || count > toEnd - to)
                    return false;
                copy(from, to, count);
                from += count;
                to += count;
                if (from == fromEnd)
                    return to == toEnd;
                if (fromEnd - from < 2)
                    return false;
                var offset = from[0] | from[1] << 8;
                from += 2;
                var length = token & 15;
                if (length == 15 && !more(ref from, fromEnd, ref length))
                    return false;
                length += MinMatch;
                if (offset == 0 || offset > to - first || length > toEnd - to)
                    return false;
                if (offset >= length)
                    copy(to - offset, to, length);
                else
                    repeat(to, offset, length);
                to += length;
            }
            return false;
        }
    }

    private static bool more(ref byte* from, byte* end, ref int length)
    {
        while (from < end)
        {
            var next = *from++;
            length += next;
            if (next != 255)
                return length >= 0;
        }
        return false;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void copy(byte* from, byte* to, int count)
    {
        if (count > 32)
        {
            Unsafe.CopyBlockUnaligned(to, from, (uint)count);
            return;
        }
        for (; count >= 4; count -= 4, from += 4, to += 4)
            Unsafe.WriteUnaligned(to, Unsafe.ReadUnaligned<uint>(from));
        for (; count > 0; count--)
            *to++ = *from++;
    }

    // A match that reads what it writes: its first offset bytes over and over (one colour, for an offset of 4).
    private static void repeat(byte* to, int offset, int length)
    {
        if (offset == 4 && ((nint)to & 3) == 0)
        {
            new Span<uint>(to, length >> 2).Fill(Unsafe.ReadUnaligned<uint>(to - 4));
            to += length & ~3;
            length &= 3;
        }
        // Every piece doubles what there is to copy from.
        for (var from = to - offset; length > 0;)
        {
            var piece = (int)Math.Min(to - from, length);
            copy(from, to, piece);
            to += piece;
            length -= piece;
        }
    }
}
