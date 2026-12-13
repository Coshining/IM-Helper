using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;

namespace IMHelper.Extensions.V1
{
    [AttributeUsage(AttributeTargets.Field)]
    internal sealed class RuleAttribute : Attribute
    {
        public int Min = Int32.MinValue;
        public string Values;
        public bool Time, Optional;

        internal static RuleAttribute Get(FieldInfo field)
        {
            return field.GetCustomAttribute<RuleAttribute>() ?? new RuleAttribute();
        }

        internal void Check(object value, string path)
        {
            if (value == null) return;
            var text = Convert.ToString(value, CultureInfo.InvariantCulture);
            DateTimeOffset parsed;
            if ((Values != null && !Values.Split('|').Contains(text)) ||
                (value is int && (int)value < Min) || (value is string && text.Length < Min) ||
                (Time && (!Regex.IsMatch(text, @"^\d{4}-\d\d-\d\dT\d\d:\d\d:\d\d(\.\d+)?(Z|[+-]\d\d:\d\d)$") ||
                !DateTimeOffset.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.None, out parsed))))
                throw new InvalidDataException(path);
        }
    }

    internal sealed class JsonValue
    {
        internal string Text;
        internal object Scalar;
        internal Dictionary<string, JsonValue> Fields;
        internal List<JsonValue> Items;

        internal object Bind(Type type, string path)
        {
            if (type == null) throw new InvalidDataException("method");
            if (type == typeof(int?) && Fields == null && Items == null && Text == null && !(Scalar is bool))
                return Scalar;
            if (type == typeof(string) && Text != null) return Text;
            if (Scalar != null && Scalar.GetType() == type) return Scalar;
            if (type.IsArray && Items != null)
            {
                Type element = type.GetElementType();
                var array = Array.CreateInstance(element, Items.Count);
                for (int index = 0; index < Items.Count; index++)
                    array.SetValue(Items[index].Bind(element, path + "[" + index + "]"), index);
                return array;
            }
            if (Fields == null || type.Namespace != typeof(Chat).Namespace) throw new InvalidDataException(path);
            var result = Activator.CreateInstance(type);
            int matched = 0;
            foreach (var field in type.GetFields())
            {
                var key = path + "." + field.Name;
                var rule = RuleAttribute.Get(field);
                JsonValue node;
                if (!Fields.TryGetValue(field.Name, out node))
                {
                    if (rule.Optional) continue;
                    throw new InvalidDataException(key);
                }
                var value = node.Bind(field.FieldType, key);
                rule.Check(value, key);
                field.SetValue(result, value);
                matched++;
            }
            if (matched != Fields.Count) throw new InvalidDataException(path + ".additionalProperties");
            return result;
        }
    }

    internal sealed class Codec
    {
        internal const int Limit = 262144;
        internal static readonly Encoding Utf8 = new UTF8Encoding(false, true);
        private readonly string source;
        private int offset;
        private Codec(string source) { this.source = source; }
        private char Current { get { return offset < source.Length ? source[offset] : '\0'; } }

        internal static JsonValue Parse(string source)
        {
            if (source.Length > Limit) throw new InvalidDataException("frame.length");
            var reader = new Codec(source);
            var value = reader.Read(0);
            reader.Space();
            if (reader.offset != source.Length) throw new InvalidDataException("frame.end");
            return value;
        }

        private void Space() { while (Current == ' ' || Current == '\t') offset++; }
        private bool Take(char token)
        {
            Space();
            if (Current != token) return false;
            offset++;
            return true;
        }

        private string Quoted()
        {
            if (!Take('"')) throw new InvalidDataException("frame.string");
            var text = new StringBuilder();
            while (Current != '"')
            {
                if (Current < ' ') throw new InvalidDataException("frame.string");
                char ch = source[offset++];
                if (ch != '\\') { text.Append(ch); continue; }
                if (Current == 'u')
                {
                    int code;
                    if (++offset + 4 > source.Length || !Int32.TryParse(source.Substring(offset, 4),
                        NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out code))
                        throw new InvalidDataException("frame.unicode");
                    offset += 4;
                    text.Append((char)code);
                    continue;
                }
                int index = "\"\\/bfnrt".IndexOf(Current);
                if (index < 0) throw new InvalidDataException("frame.escape");
                text.Append("\"\\/\b\f\n\r\t"[index]);
                offset++;
            }
            offset++;
            var result = text.ToString();
            Utf8.GetByteCount(result);
            return result;
        }

        private JsonValue Read(int depth)
        {
            if (depth > 16) throw new InvalidDataException("frame.depth");
            var node = new JsonValue();
            if (Take('{'))
            {
                node.Fields = new Dictionary<string, JsonValue>();
                if (Take('}')) return node;
                do
                {
                    var name = Quoted();
                    if (!Take(':') || node.Fields.ContainsKey(name)) throw new InvalidDataException("frame.key");
                    node.Fields.Add(name, Read(depth + 1));
                } while (Take(','));
                if (!Take('}')) throw new InvalidDataException("frame.object");
            }
            else if (Take('['))
            {
                node.Items = new List<JsonValue>();
                if (Take(']')) return node;
                do { node.Items.Add(Read(depth + 1)); } while (Take(','));
                if (!Take(']')) throw new InvalidDataException("frame.array");
            }
            else if (Current == '"') node.Text = Quoted();
            else
            {
                int start = offset, number;
                while (Current != '\0' && " \t,]}".IndexOf(Current) < 0) offset++;
                string token = source.Substring(start, offset - start);
                if (token == "true" || token == "false") node.Scalar = token == "true";
                else if (token != "null")
                {
                    if (!Regex.IsMatch(token, @"\A-?(0|[1-9][0-9]*)\z") || !Int32.TryParse(token,
                        NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out number))
                        throw new InvalidDataException("frame.scalar");
                    node.Scalar = number;
                }
            }
            return node;
        }

        internal static string Encode(object value)
        {
            if (value == null) return "null";
            if (value is string) return "\"" + Regex.Replace((string)value, "[\u0000-\u001f\"\\\\]",
                match => "\\u" + ((int)match.Value[0]).ToString("x4")) + "\"";
            if (value is bool) return (bool)value ? "true" : "false";
            if (value is int) return ((int)value).ToString(CultureInfo.InvariantCulture);
            if (value is Array) return "[" + String.Join(",", ((Array)value).Cast<object>().Select(Encode)) + "]";
            var fields = value.GetType().GetFields().Where(field => field.GetValue(value) != null || !RuleAttribute.Get(field).Optional);
            return "{" + String.Join(",", fields.Select(field => Encode(field.Name) + ":" + Encode(field.GetValue(value)))) + "}";
        }
    }
}
