using System;
using System.Globalization;
using System.IO;
using System.Text;

namespace BeatArenhax.CustomAvatars
{
    // Reads the ASCII FBX container ("; FBX 7.1.0 project file"). It produces the same record tree as the
    // binary reader, so FbxImporter never has to know which container a file used.
    //
    // The text format has no length prefixes, so the two rules that make it parsable are: a node's
    // property list ends at a line break (a line ending in a comma continues it, because long numeric
    // arrays are wrapped), and child blocks are delimited by braces. Arrays are written as a size marker
    // (`Vertices: *11292 {`) followed by an `a:` list, which is turned back into an array property.
    internal static class FbxAsciiReader
    {
        private const int MaxDepth = 64;

        // Stands in for an array property until its `a:` block has been read. The size after the `*`
        // is not needed: the array is as long as its `a:` list.
        private sealed class ArrayMarker
        {
            internal static readonly ArrayMarker Instance = new();
        }

        internal static FbxNode Read(byte[] file)
        {
            // FBX ASCII carries no encoding marker; the files that use non-ASCII names write UTF-8.
            Parser parser = new(Encoding.UTF8.GetString(file));
            FbxNode root = new() { Name = "" };
            while (true)
            {
                FbxNode node = parser.Node(0);
                if (node == null) break;
                root.Children.Add(node);
            }
            return root.Children.Count == 0 ? throw new InvalidDataException("the FBX file has no records") : root;
        }

        private sealed class Parser
        {
            private readonly string _text;
            private int _pos;

            internal Parser(string text)
            {
                _text = text;
            }

            private bool AtEnd => _pos >= _text.Length;

            private char Current => _pos < _text.Length ? _text[_pos] : '\0';

            internal FbxNode Node(int depth)
            {
                if (depth > MaxDepth) throw new InvalidDataException("FBX nesting is too deep");
                while (true)
                {
                    SkipBlanks();
                    if (AtEnd) return null;
                    if (Current == '\n') { _pos++; continue; }
                    if (Current == '}') return null;
                    break;
                }

                string name = ReadName();
                if (name.Length == 0) throw new InvalidDataException($"unexpected '{Current}' in the FBX text");
                if (AtEnd || Current != ':') throw new InvalidDataException($"expected ':' after '{name}' in the FBX text");
                _pos++;

                FbxNode node = new() { Name = name };
                bool continues = false;
                while (true)
                {
                    SkipBlanks();
                    if (AtEnd) break;
                    char c = Current;
                    if (c == '\n')
                    {
                        if (!continues) break;
                        _pos++;
                        continue;
                    }
                    if (c == '}') break;
                    if (c == '{')
                    {
                        _pos++;
                        while (true)
                        {
                            FbxNode child = Node(depth + 1);
                            if (child == null) break;
                            node.Children.Add(child);
                        }
                        SkipBlanks();
                        if (!AtEnd && Current == '}') _pos++;
                        CompleteArray(node);
                        return node;
                    }
                    if (c == ',') { _pos++; continues = true; continue; }
                    node.Props.Add(Value());
                    continues = false;
                }
                CompleteArray(node);
                return node;
            }

            private void SkipBlanks()
            {
                while (!AtEnd)
                {
                    char c = Current;
                    if (c is ' ' or '\t' or '\r') { _pos++; continue; }
                    if (c != ';') return;
                    while (!AtEnd && Current != '\n') _pos++;
                }
            }

            private string ReadName()
            {
                int start = _pos;
                while (!AtEnd)
                {
                    char c = Current;
                    if (c is ':' or '}' or '{' or ',' or '\n') break;
                    _pos++;
                }
                return _text[start.._pos].Trim();
            }

            private object Value()
            {
                if (Current == '*')
                {
                    // A bare `*` or an oversized count is tolerated the same way: only the marker matters.
                    _pos++;
                    while (!AtEnd && char.IsDigit(Current)) _pos++;
                    return ArrayMarker.Instance;
                }
                if (Current == '"') return ReadQuoted();
                int tokenStart = _pos;
                while (!AtEnd)
                {
                    char c = Current;
                    if (c is ',' or '\n' or '}' or '{' or ':' || char.IsWhiteSpace(c)) break;
                    _pos++;
                }
                if (_pos == tokenStart) { _pos++; return ""; }
                string token = _text[tokenStart.._pos];
                return long.TryParse(token, NumberStyles.Integer, CultureInfo.InvariantCulture, out long integer)
                    ? integer
                    : double.TryParse(token, NumberStyles.Float, CultureInfo.InvariantCulture, out double number) ? number : token;
            }

            private string ReadQuoted()
            {
                _pos++; // opening quote
                StringBuilder builder = new();
                while (!AtEnd)
                {
                    char c = Current;
                    _pos++;
                    if (c == '"') break;
                    if (c == '\\' && !AtEnd)
                    {
                        char escaped = Current;
                        _pos++;
                        _ = builder.Append(escaped);
                        continue;
                    }
                    _ = builder.Append(c);
                }
                return builder.ToString();
            }

            // Turns `x: *8 { a: 0,1,2 }` into `x: <array>` and drops the discarded `a` block.
            private static void CompleteArray(FbxNode node)
            {
                int marker = -1;
                for (int i = 0; i < node.Props.Count; i++)
                    if (node.Props[i] is ArrayMarker) { marker = i; break; }
                if (marker < 0) return;
                FbxNode data = node.Child("a");
                if (data == null)
                {
                    node.Props[marker] = Array.Empty<double>();
                    return;
                }
                _ = node.Children.Remove(data);
                bool integral = true;
                bool fitsInt = true;
                foreach (object value in data.Props)
                {
                    if (value is not long number) { integral = false; break; }
                    if (number is < int.MinValue or > int.MaxValue) fitsInt = false;
                }
                if (integral && fitsInt)
                {
                    int[] values = new int[data.Props.Count];
                    for (int i = 0; i < values.Length; i++) values[i] = (int)(long)data.Props[i];
                    node.Props[marker] = values;
                }
                else if (integral)
                {
                    long[] values = new long[data.Props.Count];
                    for (int i = 0; i < values.Length; i++) values[i] = (long)data.Props[i];
                    node.Props[marker] = values;
                }
                else
                {
                    double[] values = new double[data.Props.Count];
                    for (int i = 0; i < values.Length; i++) values[i] = ToDouble(data.Props[i]);
                    node.Props[marker] = values;
                }
            }

            private static double ToDouble(object value) => value switch
            {
                double d => d,
                long l => l,
                string s when double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out double parsed) => parsed,
                _ => 0,
            };
        }
    }
}
