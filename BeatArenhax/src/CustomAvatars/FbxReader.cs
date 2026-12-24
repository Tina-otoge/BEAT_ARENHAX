using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;

namespace BeatArenhax.CustomAvatars
{
    // One record of a binary FBX file: a name, typed properties and child records. Array properties are
    // returned as float[]/double[]/int[]/long[]/byte[], scalars as bool/short/int/long/float/double and
    // strings as string.
    internal sealed class FbxNode
    {
        internal string Name = "";
        internal readonly List<object> Props = [];
        internal readonly List<FbxNode> Children = [];

        internal FbxNode Child(string name)
        {
            foreach (FbxNode child in Children)
                if (child.Name == name) return child;
            return null;
        }

        internal IEnumerable<FbxNode> ChildrenNamed(string name)
        {
            foreach (FbxNode child in Children)
                if (child.Name == name) yield return child;
        }

        internal long Long(int index) => index < Props.Count ? Props[index] switch
        {
            long l => l,
            int i => i,
            short s => s,
            double d => (long)d,
            float f => (long)f,
            _ => 0,
        } : 0;

        internal double Double(int index) => index < Props.Count ? Props[index] switch
        {
            double d => d,
            float f => f,
            long l => l,
            int i => i,
            short s => s,
            _ => 0,
        } : 0;

        // Property as text. Object names differ by container: binary FBX stores them as
        // "Name\0\x01Class", while ASCII FBX writes them as "Class::Name" (and the class of a stimulus or
        // deformer as a bare "SubDeformer::"). Both are reduced to just the name or class.
        internal string Text(int index)
        {
            if (index >= Props.Count || Props[index] is not string text) return "";
            int separator = text.IndexOf('\0');
            if (separator >= 0) return text[..separator];
            int prefix = text.IndexOf("::", StringComparison.Ordinal);
            if (prefix < 0) return text;
            string after = text[(prefix + 2)..];
            return after.Length > 0 ? after : text[..prefix];
        }

        // Numeric array property widened to double, whatever type the file stored it as.
        internal double[] Doubles(int index = 0)
        {
            if (index >= Props.Count) return [];
            switch (Props[index])
            {
                case double[] d: return d;
                case float[] f:
                    {
                        double[] result = new double[f.Length];
                        for (int i = 0; i < f.Length; i++) result[i] = f[i];
                        return result;
                    }
                case int[] n:
                    {
                        double[] result = new double[n.Length];
                        for (int i = 0; i < n.Length; i++) result[i] = n[i];
                        return result;
                    }
                case long[] l:
                    {
                        double[] result = new double[l.Length];
                        for (int i = 0; i < l.Length; i++) result[i] = l[i];
                        return result;
                    }
                default: return [];
            }
        }

        internal int[] Ints(int index = 0)
        {
            if (index >= Props.Count) return [];
            switch (Props[index])
            {
                case int[] n: return n;
                case long[] l:
                    {
                        int[] result = new int[l.Length];
                        for (int i = 0; i < l.Length; i++) result[i] = (int)l[i];
                        return result;
                    }
                case double[] d:
                    {
                        int[] result = new int[d.Length];
                        for (int i = 0; i < d.Length; i++) result[i] = (int)d[i];
                        return result;
                    }
                case float[] f:
                    {
                        int[] result = new int[f.Length];
                        for (int i = 0; i < f.Length; i++) result[i] = (int)f[i];
                        return result;
                    }
                default: return [];
            }
        }
    }

    // Reads an FBX file. The binary container (versions 7100-7700) is the common case; the ASCII text
    // container ("; FBX 7.1.0 project file", older 3ds Max/Maya exports) is parsed by FbxAsciiReader. Both
    // produce the same record tree, so FbxImporter never has to know which one it got. Neither reader
    // knows what the records mean.
    internal static class FbxReader
    {
        private const int HeaderLength = 27;
        private const int MaxDepth = 64;
        private const int MaxArrayLength = 64 * 1024 * 1024;
        // Deflate cannot expand data by more than about 1032:1, so a compressed array that claims to be
        // larger than that is corrupt; it is rejected before anything is allocated for it.
        private const long MaxInflateRatio = 1032;
        // All arrays of one file together may not decode to more than this.
        private const long MaxArrayBytesPerFile = 1L << 30;

        internal static FbxNode Read(byte[] file)
        {
            if (IsAscii(file)) return FbxAsciiReader.Read(file);
            if (file.Length < HeaderLength + 13)
                throw new InvalidDataException("file is too small to be an FBX model");
            if (!Encoding.ASCII.GetString(file, 0, 20).StartsWith("Kaydara FBX Binary", StringComparison.Ordinal))
                throw new InvalidDataException("not an FBX file (expected a binary FBX or an ASCII FBX project file)");
            uint version = BinaryPrimitives.ReadUInt32LittleEndian(file.AsSpan(23));
            BinaryParser parser = new(file, version >= 7500);
            FbxNode root = new() { Name = "" };
            int position = HeaderLength;
            while (position + parser.RecordHeaderLength <= file.Length)
            {
                FbxNode node = parser.ReadNode(ref position, file.Length, 0);
                if (node == null) break;
                root.Children.Add(node);
            }
            return root.Children.Count == 0 ? throw new InvalidDataException("the FBX file has no records") : root;
        }

        // ASCII FBX starts with a comment line, which is a ";" at the very start of the file.
        private static bool IsAscii(byte[] file)
        {
            for (int i = 0; i < Math.Min(file.Length, 64); i++)
            {
                byte b = file[i];
                if (b is (byte)' ' or (byte)'\t' or (byte)'\r' or (byte)'\n') continue;
                return b == (byte)';';
            }
            return false;
        }

        // Throws unless `length` bytes starting at `position` lie before `limit`. Every read of the file
        // goes through this, so a corrupt length or offset fails as InvalidDataException rather than
        // as an out-of-range slice.
        private static void Need(long position, long length, long limit, string what)
        {
            if (length < 0 || position < 0 || position + length > limit)
                throw new InvalidDataException(what);
        }

        // The binary container. One instance reads one file, so the decoded-array budget is per file.
        private sealed class BinaryParser(byte[] file, bool wide)
        {
            private long _arrayBudget = MaxArrayBytesPerFile;

            internal int RecordHeaderLength => wide ? 25 : 13;

            // Reads one record that must end by `limit` (the parent's end, or the end of the file).
            internal FbxNode ReadNode(ref int position, long limit, int depth)
            {
                if (depth > MaxDepth) throw new InvalidDataException("FBX nesting is too deep");
                Need(position, RecordHeaderLength, limit, "FBX record header is truncated");
                long end, propertyCount, propertyListLength;
                int nameLength;
                ReadOnlySpan<byte> data = file;
                if (wide)
                {
                    end = (long)BinaryPrimitives.ReadUInt64LittleEndian(data[position..]);
                    propertyCount = (long)BinaryPrimitives.ReadUInt64LittleEndian(data[(position + 8)..]);
                    propertyListLength = (long)BinaryPrimitives.ReadUInt64LittleEndian(data[(position + 16)..]);
                    nameLength = data[position + 24];
                }
                else
                {
                    end = BinaryPrimitives.ReadUInt32LittleEndian(data[position..]);
                    propertyCount = BinaryPrimitives.ReadUInt32LittleEndian(data[(position + 4)..]);
                    propertyListLength = BinaryPrimitives.ReadUInt32LittleEndian(data[(position + 8)..]);
                    nameLength = data[position + 12];
                }
                position += RecordHeaderLength;
                if (end == 0) return null; // null record: terminates a child list
                // The end must lie after the name, which also guarantees progress: a record can never
                // send the reader backwards into an endless loop.
                if (end > limit || end < position + nameLength)
                    throw new InvalidDataException("FBX record is corrupt");

                FbxNode node = new() { Name = Encoding.ASCII.GetString(file, position, nameLength) };
                position += nameLength;
                // Every property takes at least one byte, so the count cannot exceed the list length.
                if (propertyListLength < 0 || position + propertyListLength > end
                    || propertyCount < 0 || propertyCount > propertyListLength)
                    throw new InvalidDataException("FBX property list is corrupt");
                int propertiesEnd = position + (int)propertyListLength;
                for (long i = 0; i < propertyCount; i++)
                    node.Props.Add(ReadProperty(ref position, propertiesEnd));
                position = propertiesEnd;
                while (position < end)
                {
                    FbxNode child = ReadNode(ref position, end, depth + 1);
                    if (child == null) continue;
                    node.Children.Add(child);
                }
                position = (int)end;
                return node;
            }

            private object ReadProperty(ref int position, int limit)
            {
                if (position >= limit) throw new InvalidDataException("FBX property is truncated");
                char type = (char)file[position++];
                ReadOnlySpan<byte> data = file;
                const string truncated = "FBX property is truncated";
                switch (type)
                {
                    case 'Y': { Need(position, 2, limit, truncated); short v = BinaryPrimitives.ReadInt16LittleEndian(data[position..]); position += 2; return v; }
                    case 'C': { Need(position, 1, limit, truncated); bool v = file[position] != 0; position += 1; return v; }
                    case 'I': { Need(position, 4, limit, truncated); int v = BinaryPrimitives.ReadInt32LittleEndian(data[position..]); position += 4; return v; }
                    case 'F': { Need(position, 4, limit, truncated); float v = BinaryPrimitives.ReadSingleLittleEndian(data[position..]); position += 4; return v; }
                    case 'D': { Need(position, 8, limit, truncated); double v = BinaryPrimitives.ReadDoubleLittleEndian(data[position..]); position += 8; return v; }
                    case 'L': { Need(position, 8, limit, truncated); long v = BinaryPrimitives.ReadInt64LittleEndian(data[position..]); position += 8; return v; }
                    case 'S':
                        {
                            Need(position, 4, limit, truncated);
                            long length = BinaryPrimitives.ReadUInt32LittleEndian(data[position..]);
                            position += 4;
                            Need(position, length, limit, "FBX string is truncated");
                            string text = Encoding.UTF8.GetString(file, position, (int)length);
                            position += (int)length;
                            return text;
                        }
                    case 'R':
                        {
                            Need(position, 4, limit, truncated);
                            long length = BinaryPrimitives.ReadUInt32LittleEndian(data[position..]);
                            position += 4;
                            Need(position, length, limit, "FBX blob is truncated");
                            byte[] bytes = file.AsSpan(position, (int)length).ToArray();
                            position += (int)length;
                            return bytes;
                        }
                    case 'f':
                    case 'd':
                    case 'l':
                    case 'i':
                    case 'b':
                        return ReadArray(ref position, limit, type);
                    default:
                        throw new InvalidDataException($"unknown FBX property type '{type}'");
                }
            }

            private object ReadArray(ref int position, int limit, char type)
            {
                Need(position, 12, limit, "FBX array header is truncated");
                ReadOnlySpan<byte> data = file;
                long count = BinaryPrimitives.ReadUInt32LittleEndian(data[position..]);
                uint encoding = BinaryPrimitives.ReadUInt32LittleEndian(data[(position + 4)..]);
                long compressedLength = BinaryPrimitives.ReadUInt32LittleEndian(data[(position + 8)..]);
                position += 12;
                if (count > MaxArrayLength) throw new InvalidDataException("FBX array is too large");
                Need(position, compressedLength, limit, "FBX array is truncated");
                int elementSize = type switch { 'f' => 4, 'i' => 4, 'd' => 8, 'l' => 8, _ => 1 };
                long decodedLength = count * elementSize;
                if (encoding == 1)
                {
                    if (decodedLength > (compressedLength * MaxInflateRatio) + 64)
                        throw new InvalidDataException("FBX array claims more data than its compressed size can hold");
                }
                else if (compressedLength != decodedLength)
                {
                    throw new InvalidDataException("FBX array size mismatch");
                }
                _arrayBudget -= decodedLength;
                if (_arrayBudget < 0) throw new InvalidDataException("FBX file holds too much array data");

                int start = position;
                int length = (int)compressedLength;
                position += length;
                bool compressed = encoding == 1;
                return type switch
                {
                    'f' => Decode<float>(start, length, compressed, (int)count),
                    'd' => Decode<double>(start, length, compressed, (int)count),
                    'i' => Decode<int>(start, length, compressed, (int)count),
                    'l' => Decode<long>(start, length, compressed, (int)count),
                    _ => Decode<byte>(start, length, compressed, (int)count),
                };
            }

            // Inflates or copies the stored little-endian values straight into the typed result array.
            private T[] Decode<T>(int start, int length, bool compressed, int count) where T : unmanaged
            {
                T[] values = new T[count];
                Span<byte> target = MemoryMarshal.AsBytes(values.AsSpan());
                if (compressed)
                {
                    using MemoryStream source = new(file, start, length, false);
                    using ZLibStream zlib = new(source, CompressionMode.Decompress);
                    int read = 0;
                    while (read < target.Length)
                    {
                        int n = zlib.Read(target[read..]);
                        if (n <= 0) throw new InvalidDataException("FBX array is truncated");
                        read += n;
                    }
                }
                else
                {
                    file.AsSpan(start, length).CopyTo(target);
                }
                int elementSize = Unsafe.SizeOf<T>();
                if (!BitConverter.IsLittleEndian && elementSize > 1)
                    for (int i = 0; i < target.Length; i += elementSize) target.Slice(i, elementSize).Reverse();
                return values;
            }
        }
    }
}
