using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace ArcPractice.Library
{
    public enum JsonValueKind
    {
        Null,
        Bool,
        Int,
        Double,
        String,
        Array,
        Object
    }

    /// <summary>
    /// Lossless JSON AST preserving object key order and unknown fields in songlist / packlist.
    /// Zero external dependencies and fully compatible with Unity IL2CPP / iOS AOT.
    /// </summary>
    public sealed class JsonValue : IEquatable<JsonValue>
    {
        public JsonValueKind Kind { get; }
        public bool BoolValue { get; }
        public long IntValue { get; }
        public double DoubleValue { get; }
        public string StringValue { get; }
        public List<JsonValue> ArrayValue { get; }
        public List<KeyValuePair<string, JsonValue>> ObjectValue { get; }

        public static readonly JsonValue Null = new JsonValue(JsonValueKind.Null);

        private JsonValue(JsonValueKind kind)
        {
            Kind = kind;
        }

        private JsonValue(bool b)
        {
            Kind = JsonValueKind.Bool;
            BoolValue = b;
        }

        private JsonValue(long i)
        {
            Kind = JsonValueKind.Int;
            IntValue = i;
            DoubleValue = i;
        }

        private JsonValue(double d)
        {
            Kind = JsonValueKind.Double;
            DoubleValue = d;
        }

        private JsonValue(string s)
        {
            Kind = JsonValueKind.String;
            StringValue = s ?? string.Empty;
        }

        private JsonValue(List<JsonValue> array)
        {
            Kind = JsonValueKind.Array;
            ArrayValue = array ?? new List<JsonValue>();
        }

        private JsonValue(List<KeyValuePair<string, JsonValue>> obj)
        {
            Kind = JsonValueKind.Object;
            ObjectValue = obj ?? new List<KeyValuePair<string, JsonValue>>();
        }

        public static JsonValue FromBool(bool b) => new JsonValue(b);
        public static JsonValue FromInt(long i) => new JsonValue(i);
        public static JsonValue FromDouble(double d) => new JsonValue(d);
        public static JsonValue FromString(string s) => new JsonValue(s);
        public static JsonValue FromArray(List<JsonValue> items) => new JsonValue(items);
        public static JsonValue FromObject(List<KeyValuePair<string, JsonValue>> pairs) => new JsonValue(pairs);

        public bool TryGetProperty(string name, out JsonValue value)
        {
            if (Kind == JsonValueKind.Object && ObjectValue != null)
            {
                for (int i = 0; i < ObjectValue.Count; i++)
                {
                    if (string.Equals(ObjectValue[i].Key, name, StringComparison.Ordinal))
                    {
                        value = ObjectValue[i].Value;
                        return true;
                    }
                }
            }
            value = null;
            return false;
        }

        public int AsInt(int fallback = 0)
        {
            if (Kind == JsonValueKind.Int) return (int)IntValue;
            if (Kind == JsonValueKind.Double) return (int)DoubleValue;
            return fallback;
        }

        public long AsLong(long fallback = 0)
        {
            if (Kind == JsonValueKind.Int) return IntValue;
            if (Kind == JsonValueKind.Double) return (long)DoubleValue;
            return fallback;
        }

        public double AsDouble(double fallback = 0.0)
        {
            if (Kind == JsonValueKind.Double) return DoubleValue;
            if (Kind == JsonValueKind.Int) return IntValue;
            return fallback;
        }

        public bool AsBool(bool fallback = false) => Kind == JsonValueKind.Bool ? BoolValue : fallback;
        public string AsString(string fallback = null) => Kind == JsonValueKind.String ? StringValue : fallback;

        public JsonValue Clone()
        {
            switch (Kind)
            {
                case JsonValueKind.Null: return Null;
                case JsonValueKind.Bool: return FromBool(BoolValue);
                case JsonValueKind.Int: return FromInt(IntValue);
                case JsonValueKind.Double: return FromDouble(DoubleValue);
                case JsonValueKind.String: return FromString(StringValue);
                case JsonValueKind.Array:
                {
                    var copy = new List<JsonValue>(ArrayValue.Count);
                    for (int i = 0; i < ArrayValue.Count; i++)
                        copy.Add(ArrayValue[i].Clone());
                    return FromArray(copy);
                }
                case JsonValueKind.Object:
                {
                    var copy = new List<KeyValuePair<string, JsonValue>>(ObjectValue.Count);
                    for (int i = 0; i < ObjectValue.Count; i++)
                        copy.Add(new KeyValuePair<string, JsonValue>(ObjectValue[i].Key, ObjectValue[i].Value.Clone()));
                    return FromObject(copy);
                }
                default: return Null;
            }
        }

        public bool Equals(JsonValue other)
        {
            if (ReferenceEquals(this, other)) return true;
            if (other == null || Kind != other.Kind) return false;
            switch (Kind)
            {
                case JsonValueKind.Null: return true;
                case JsonValueKind.Bool: return BoolValue == other.BoolValue;
                case JsonValueKind.Int: return IntValue == other.IntValue;
                case JsonValueKind.Double: return DoubleValue.Equals(other.DoubleValue);
                case JsonValueKind.String: return string.Equals(StringValue, other.StringValue, StringComparison.Ordinal);
                case JsonValueKind.Array:
                    if (ArrayValue.Count != other.ArrayValue.Count) return false;
                    for (int i = 0; i < ArrayValue.Count; i++)
                        if (!ArrayValue[i].Equals(other.ArrayValue[i])) return false;
                    return true;
                case JsonValueKind.Object:
                    if (ObjectValue.Count != other.ObjectValue.Count) return false;
                    for (int i = 0; i < ObjectValue.Count; i++)
                    {
                        if (!string.Equals(ObjectValue[i].Key, other.ObjectValue[i].Key, StringComparison.Ordinal)) return false;
                        if (!ObjectValue[i].Value.Equals(other.ObjectValue[i].Value)) return false;
                    }
                    return true;
                default: return false;
            }
        }

        public override bool Equals(object obj) => obj is JsonValue other && Equals(other);
        public override int GetHashCode() => (int)Kind;

        public static JsonValue Parse(string json) => JsonParser.Parse(json);
        public static JsonValue Parse(byte[] utf8Bytes)
        {
            if (utf8Bytes == null) throw new ArgumentNullException(nameof(utf8Bytes));
            int offset = (utf8Bytes.Length >= 3 && utf8Bytes[0] == 0xEF && utf8Bytes[1] == 0xBB && utf8Bytes[2] == 0xBF) ? 3 : 0;
            string text = Encoding.UTF8.GetString(utf8Bytes, offset, utf8Bytes.Length - offset);
            return JsonParser.Parse(text);
        }
    }

    /// <summary>Zero-dependency RFC 8259 recursive-descent JSON parser.</summary>
    public static class JsonParser
    {
        public static JsonValue Parse(string json)
        {
            if (json == null) throw new ArgumentNullException(nameof(json));
            int pos = 0;
            if (json.Length > 0 && json[0] == '\uFEFF') pos = 1;
            SkipWhitespace(json, ref pos);
            var val = ParseValue(json, ref pos);
            SkipWhitespace(json, ref pos);
            if (pos != json.Length)
                throw new FormatException($"Unexpected trailing character '{json[pos]}' at position {pos}.");
            return val;
        }

        private static JsonValue ParseValue(string s, ref int pos)
        {
            SkipWhitespace(s, ref pos);
            if (pos >= s.Length) throw new FormatException("Unexpected end of JSON input.");

            char c = s[pos];
            switch (c)
            {
                case '{': return ParseObject(s, ref pos);
                case '[': return ParseArray(s, ref pos);
                case '"': return JsonValue.FromString(ParseString(s, ref pos));
                case 't':
                    ExpectLiteral(s, ref pos, "true");
                    return JsonValue.FromBool(true);
                case 'f':
                    ExpectLiteral(s, ref pos, "false");
                    return JsonValue.FromBool(false);
                case 'n':
                    ExpectLiteral(s, ref pos, "null");
                    return JsonValue.Null;
                default:
                    if (c == '-' || (c >= '0' && c <= '9'))
                        return ParseNumber(s, ref pos);
                    throw new FormatException($"Unexpected character '{c}' at position {pos}.");
            }
        }

        private static JsonValue ParseObject(string s, ref int pos)
        {
            pos++; // '{'
            var pairs = new List<KeyValuePair<string, JsonValue>>();
            SkipWhitespace(s, ref pos);
            if (pos < s.Length && s[pos] == '}')
            {
                pos++;
                return JsonValue.FromObject(pairs);
            }

            while (true)
            {
                SkipWhitespace(s, ref pos);
                if (pos >= s.Length || s[pos] != '"')
                    throw new FormatException($"Expected property name string at position {pos}.");
                string key = ParseString(s, ref pos);

                SkipWhitespace(s, ref pos);
                if (pos >= s.Length || s[pos] != ':')
                    throw new FormatException($"Expected ':' after key '{key}' at position {pos}.");
                pos++;

                var value = ParseValue(s, ref pos);
                pairs.Add(new KeyValuePair<string, JsonValue>(key, value));

                SkipWhitespace(s, ref pos);
                if (pos >= s.Length) throw new FormatException("Unterminated JSON object.");
                if (s[pos] == '}') { pos++; break; }
                if (s[pos] != ',') throw new FormatException($"Expected ',' or '}}' at position {pos}.");
                pos++;
            }

            return JsonValue.FromObject(pairs);
        }

        private static JsonValue ParseArray(string s, ref int pos)
        {
            pos++; // '['
            var items = new List<JsonValue>();
            SkipWhitespace(s, ref pos);
            if (pos < s.Length && s[pos] == ']')
            {
                pos++;
                return JsonValue.FromArray(items);
            }

            while (true)
            {
                items.Add(ParseValue(s, ref pos));
                SkipWhitespace(s, ref pos);
                if (pos >= s.Length) throw new FormatException("Unterminated JSON array.");
                if (s[pos] == ']') { pos++; break; }
                if (s[pos] != ',') throw new FormatException($"Expected ',' or ']' at position {pos}.");
                pos++;
            }

            return JsonValue.FromArray(items);
        }

        private static string ParseString(string s, ref int pos)
        {
            pos++; // opening '"'
            var sb = new StringBuilder();
            while (pos < s.Length)
            {
                char c = s[pos++];
                if (c == '"') return sb.ToString();
                if (c == '\\')
                {
                    if (pos >= s.Length) throw new FormatException("Unterminated escape sequence.");
                    char esc = s[pos++];
                    switch (esc)
                    {
                        case '"': sb.Append('"'); break;
                        case '\\': sb.Append('\\'); break;
                        case '/': sb.Append('/'); break;
                        case 'b': sb.Append('\b'); break;
                        case 'f': sb.Append('\f'); break;
                        case 'n': sb.Append('\n'); break;
                        case 'r': sb.Append('\r'); break;
                        case 't': sb.Append('\t'); break;
                        case 'u':
                            if (pos + 4 > s.Length) throw new FormatException("Incomplete \\u escape.");
                            string hex = s.Substring(pos, 4);
                            pos += 4;
                            if (!ushort.TryParse(hex, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out ushort codeUnit))
                                throw new FormatException($"Invalid \\u escape '\\u{hex}'.");
                            sb.Append((char)codeUnit);
                            break;
                        default:
                            throw new FormatException($"Invalid escape character '\\{esc}'.");
                    }
                }
                else
                {
                    sb.Append(c);
                }
            }
            throw new FormatException("Unterminated JSON string.");
        }

        private static JsonValue ParseNumber(string s, ref int pos)
        {
            int start = pos;
            bool isFloat = false;
            if (s[pos] == '-') pos++;
            while (pos < s.Length && s[pos] >= '0' && s[pos] <= '9') pos++;
            if (pos < s.Length && s[pos] == '.')
            {
                isFloat = true;
                pos++;
                while (pos < s.Length && s[pos] >= '0' && s[pos] <= '9') pos++;
            }
            if (pos < s.Length && (s[pos] == 'e' || s[pos] == 'E'))
            {
                isFloat = true;
                pos++;
                if (pos < s.Length && (s[pos] == '+' || s[pos] == '-')) pos++;
                while (pos < s.Length && s[pos] >= '0' && s[pos] <= '9') pos++;
            }

            string token = s.Substring(start, pos - start);
            if (!isFloat && long.TryParse(token, NumberStyles.Integer, CultureInfo.InvariantCulture, out long lVal))
                return JsonValue.FromInt(lVal);
            if (double.TryParse(token, NumberStyles.Float, CultureInfo.InvariantCulture, out double dVal))
                return JsonValue.FromDouble(dVal);
            throw new FormatException($"Invalid JSON number '{token}'.");
        }

        private static void ExpectLiteral(string s, ref int pos, string literal)
        {
            if (pos + literal.Length > s.Length || string.CompareOrdinal(s, pos, literal, 0, literal.Length) != 0)
                throw new FormatException($"Expected '{literal}' at position {pos}.");
            pos += literal.Length;
        }

        private static void SkipWhitespace(string s, ref int pos)
        {
            while (pos < s.Length)
            {
                char c = s[pos];
                if (c == ' ' || c == '\t' || c == '\r' || c == '\n') pos++;
                else break;
            }
        }
    }

    /// <summary>Strict UTF-8 (no BOM) + 4-space indentation JSON serializer that never escapes '/'.</summary>
    public static class FourSpaceJsonSerializer
    {
        public static readonly UTF8Encoding Utf8NoBom = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);

        public static string Serialize(JsonValue value)
        {
            var sb = new StringBuilder();
            Write(value ?? JsonValue.Null, 0, sb);
            sb.Append('\n');
            return sb.ToString();
        }

        public static byte[] SerializeUtf8Bytes(JsonValue value)
        {
            return Utf8NoBom.GetBytes(Serialize(value));
        }

        private static void Write(JsonValue value, int indentLevel, StringBuilder sb)
        {
            switch (value.Kind)
            {
                case JsonValueKind.Null:
                    sb.Append("null");
                    break;
                case JsonValueKind.Bool:
                    sb.Append(value.BoolValue ? "true" : "false");
                    break;
                case JsonValueKind.Int:
                    sb.Append(value.IntValue.ToString(CultureInfo.InvariantCulture));
                    break;
                case JsonValueKind.Double:
                {
                    double d = value.DoubleValue;
                    if (double.IsNaN(d) || double.IsInfinity(d))
                    {
                        sb.Append('0');
                    }
                    else
                    {
                        string text = d.ToString("G15", CultureInfo.InvariantCulture);
                        if (text.EndsWith(".0", StringComparison.Ordinal))
                            text = text.Substring(0, text.Length - 2);
                        sb.Append(text);
                    }
                    break;
                }
                case JsonValueKind.String:
                    WriteEscapedString(value.StringValue, sb);
                    break;
                case JsonValueKind.Array:
                {
                    var items = value.ArrayValue;
                    if (items.Count == 0)
                    {
                        sb.Append("[]");
                        return;
                    }
                    sb.Append("[\n");
                    string childIndent = Indent(indentLevel + 1);
                    string closeIndent = Indent(indentLevel);
                    for (int i = 0; i < items.Count; i++)
                    {
                        sb.Append(childIndent);
                        Write(items[i], indentLevel + 1, sb);
                        if (i + 1 < items.Count) sb.Append(',');
                        sb.Append('\n');
                    }
                    sb.Append(closeIndent);
                    sb.Append(']');
                    break;
                }
                case JsonValueKind.Object:
                {
                    var pairs = value.ObjectValue;
                    if (pairs.Count == 0)
                    {
                        sb.Append("{}");
                        return;
                    }
                    sb.Append("{\n");
                    string childIndent = Indent(indentLevel + 1);
                    string closeIndent = Indent(indentLevel);
                    for (int i = 0; i < pairs.Count; i++)
                    {
                        sb.Append(childIndent);
                        WriteEscapedString(pairs[i].Key, sb);
                        sb.Append(": ");
                        Write(pairs[i].Value, indentLevel + 1, sb);
                        if (i + 1 < pairs.Count) sb.Append(',');
                        sb.Append('\n');
                    }
                    sb.Append(closeIndent);
                    sb.Append('}');
                    break;
                }
            }
        }

        private static void WriteEscapedString(string str, StringBuilder sb)
        {
            sb.Append('"');
            if (!string.IsNullOrEmpty(str))
            {
                for (int i = 0; i < str.Length; i++)
                {
                    char c = str[i];
                    switch (c)
                    {
                        case '"': sb.Append("\\\""); break;
                        case '\\': sb.Append("\\\\"); break;
                        case '\b': sb.Append("\\b"); break;
                        case '\f': sb.Append("\\f"); break;
                        case '\n': sb.Append("\\n"); break;
                        case '\r': sb.Append("\\r"); break;
                        case '\t': sb.Append("\\t"); break;
                        default:
                            // Never escape '/' (solidus)
                            if (c < 0x20)
                                sb.AppendFormat(CultureInfo.InvariantCulture, "\\u{0:x4}", (int)c);
                            else
                                sb.Append(c);
                            break;
                    }
                }
            }
            sb.Append('"');
        }

        private static string Indent(int level) => new string(' ', level * 4);
    }

    // MARK: - Songlist, Packlist & Category Models

    public sealed class DifficultyEntry
    {
        public int RatingClass { get; set; }
        public string ChartDesigner { get; set; }
        public string JacketDesigner { get; set; }
        public int Rating { get; set; }
        public bool RatingPlus { get; set; }
        public List<KeyValuePair<string, JsonValue>> ExtraFields { get; }

        public DifficultyEntry(
            int ratingClass,
            string chartDesigner = "",
            string jacketDesigner = "",
            int rating = 1,
            bool ratingPlus = false,
            List<KeyValuePair<string, JsonValue>> extraFields = null)
        {
            RatingClass = ratingClass;
            ChartDesigner = chartDesigner ?? string.Empty;
            JacketDesigner = jacketDesigner ?? string.Empty;
            Rating = rating;
            RatingPlus = ratingPlus;
            ExtraFields = extraFields ?? new List<KeyValuePair<string, JsonValue>>();
        }

        public DifficultyEntry Clone()
        {
            var extraCopy = new List<KeyValuePair<string, JsonValue>>(ExtraFields.Count);
            for (int i = 0; i < ExtraFields.Count; i++)
                extraCopy.Add(new KeyValuePair<string, JsonValue>(ExtraFields[i].Key, ExtraFields[i].Value.Clone()));
            return new DifficultyEntry(RatingClass, ChartDesigner, JacketDesigner, Rating, RatingPlus, extraCopy);
        }

        public JsonValue ToJson()
        {
            var pairs = new List<KeyValuePair<string, JsonValue>>
            {
                new KeyValuePair<string, JsonValue>("ratingClass", JsonValue.FromInt(RatingClass)),
                new KeyValuePair<string, JsonValue>("chartDesigner", JsonValue.FromString(ChartDesigner)),
                new KeyValuePair<string, JsonValue>("jacketDesigner", JsonValue.FromString(JacketDesigner)),
                new KeyValuePair<string, JsonValue>("rating", JsonValue.FromInt(Rating))
            };
            if (RatingPlus)
                pairs.Add(new KeyValuePair<string, JsonValue>("ratingPlus", JsonValue.FromBool(true)));
            pairs.AddRange(ExtraFields);
            return JsonValue.FromObject(pairs);
        }

        public static DifficultyEntry FromJson(JsonValue obj)
        {
            var known = new HashSet<string>(StringComparer.Ordinal)
            {
                "ratingClass", "chartDesigner", "jacketDesigner", "rating", "ratingPlus"
            };
            var extra = new List<KeyValuePair<string, JsonValue>>();
            if (obj != null && obj.Kind == JsonValueKind.Object)
            {
                for (int i = 0; i < obj.ObjectValue.Count; i++)
                {
                    var kv = obj.ObjectValue[i];
                    if (!known.Contains(kv.Key))
                        extra.Add(new KeyValuePair<string, JsonValue>(kv.Key, kv.Value.Clone()));
                }
            }
            return new DifficultyEntry(
                ratingClass: obj != null && obj.TryGetProperty("ratingClass", out var rc) ? rc.AsInt(0) : 0,
                chartDesigner: obj != null && obj.TryGetProperty("chartDesigner", out var cd) ? cd.AsString("") : "",
                jacketDesigner: obj != null && obj.TryGetProperty("jacketDesigner", out var jd) ? jd.AsString("") : "",
                rating: obj != null && obj.TryGetProperty("rating", out var r) ? r.AsInt(1) : 1,
                ratingPlus: obj != null && obj.TryGetProperty("ratingPlus", out var rp) && rp.AsBool(false),
                extraFields: extra);
        }
    }

    public sealed class SongEntry
    {
        public string Id { get; set; }
        public Dictionary<string, string> TitleLocalized { get; set; }
        public string Artist { get; set; }
        public string Bpm { get; set; }
        public double BpmBase { get; set; }
        public string Set { get; set; }
        public string Category { get; set; }
        public int AudioPreview { get; set; }
        public int AudioPreviewEnd { get; set; }
        public int Side { get; set; }
        public string Bg { get; set; }
        public long Date { get; set; }
        public string Version { get; set; }
        public bool IsPinned { get; set; }
        public List<DifficultyEntry> Difficulties { get; set; }
        public List<KeyValuePair<string, JsonValue>> ExtraFields { get; }

        public SongEntry(
            string id,
            Dictionary<string, string> titleLocalized,
            string artist,
            string bpm = "120",
            double bpmBase = 120.0,
            string set = "base",
            string category = "default",
            int audioPreview = 0,
            int audioPreviewEnd = 15000,
            int side = 0,
            string bg = "base_light",
            long? date = null,
            string version = "1.0",
            List<DifficultyEntry> difficulties = null,
            List<KeyValuePair<string, JsonValue>> extraFields = null,
            bool isPinned = false)
        {
            Id = id ?? Guid.NewGuid().ToString("N");
            TitleLocalized = titleLocalized != null
                ? new Dictionary<string, string>(titleLocalized, StringComparer.Ordinal)
                : new Dictionary<string, string>(StringComparer.Ordinal) { ["en"] = Id };
            Artist = artist ?? "Unknown";
            Bpm = bpm ?? "120";
            BpmBase = bpmBase;
            Set = set ?? "base";
            Category = category ?? "default";
            AudioPreview = audioPreview;
            AudioPreviewEnd = audioPreviewEnd;
            Side = side;
            Bg = bg ?? "base_light";
            Date = date ?? DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            Version = version ?? "1.0";
            IsPinned = isPinned;
            Difficulties = difficulties ?? new List<DifficultyEntry>();
            ExtraFields = extraFields ?? new List<KeyValuePair<string, JsonValue>>();
        }

        public string DisplayTitle
        {
            get
            {
                if (TitleLocalized.TryGetValue("zh-Hans", out var zh) && !string.IsNullOrEmpty(zh)) return zh;
                if (TitleLocalized.TryGetValue("en", out var en) && !string.IsNullOrEmpty(en)) return en;
                foreach (var v in TitleLocalized.Values)
                    if (!string.IsNullOrEmpty(v)) return v;
                return Id;
            }
        }

        public SongEntry Clone()
        {
            var diffsCopy = new List<DifficultyEntry>(Difficulties.Count);
            for (int i = 0; i < Difficulties.Count; i++)
                diffsCopy.Add(Difficulties[i].Clone());
            var extraCopy = new List<KeyValuePair<string, JsonValue>>(ExtraFields.Count);
            for (int i = 0; i < ExtraFields.Count; i++)
                extraCopy.Add(new KeyValuePair<string, JsonValue>(ExtraFields[i].Key, ExtraFields[i].Value.Clone()));

            return new SongEntry(
                Id, TitleLocalized, Artist, Bpm, BpmBase, Set, Category,
                AudioPreview, AudioPreviewEnd, Side, Bg, Date, Version, diffsCopy, extraCopy, IsPinned);
        }

        public JsonValue ToJson()
        {
            var titleKeys = new List<string>(TitleLocalized.Keys);
            titleKeys.Sort(StringComparer.Ordinal);
            var titlePairs = new List<KeyValuePair<string, JsonValue>>(titleKeys.Count);
            for (int i = 0; i < titleKeys.Count; i++)
                titlePairs.Add(new KeyValuePair<string, JsonValue>(titleKeys[i], JsonValue.FromString(TitleLocalized[titleKeys[i]] ?? "")));

            var diffValues = new List<JsonValue>(Difficulties.Count);
            for (int i = 0; i < Difficulties.Count; i++)
                diffValues.Add(Difficulties[i].ToJson());

            var pairs = new List<KeyValuePair<string, JsonValue>>
            {
                new KeyValuePair<string, JsonValue>("id", JsonValue.FromString(Id)),
                new KeyValuePair<string, JsonValue>("title_localized", JsonValue.FromObject(titlePairs)),
                new KeyValuePair<string, JsonValue>("artist", JsonValue.FromString(Artist)),
                new KeyValuePair<string, JsonValue>("bpm", JsonValue.FromString(Bpm)),
                new KeyValuePair<string, JsonValue>("bpm_base", JsonValue.FromDouble(BpmBase)),
                new KeyValuePair<string, JsonValue>("set", JsonValue.FromString(Set)),
                new KeyValuePair<string, JsonValue>("category", JsonValue.FromString(Category)),
                new KeyValuePair<string, JsonValue>("audioPreview", JsonValue.FromInt(AudioPreview)),
                new KeyValuePair<string, JsonValue>("audioPreviewEnd", JsonValue.FromInt(AudioPreviewEnd)),
                new KeyValuePair<string, JsonValue>("side", JsonValue.FromInt(Side)),
                new KeyValuePair<string, JsonValue>("bg", JsonValue.FromString(Bg)),
                new KeyValuePair<string, JsonValue>("date", JsonValue.FromInt(Date)),
                new KeyValuePair<string, JsonValue>("version", JsonValue.FromString(Version)),
                new KeyValuePair<string, JsonValue>("difficulties", JsonValue.FromArray(diffValues))
            };
            if (IsPinned)
                pairs.Add(new KeyValuePair<string, JsonValue>("arc_pinned", JsonValue.FromBool(true)));
            pairs.AddRange(ExtraFields);
            return JsonValue.FromObject(pairs);
        }

        public static SongEntry FromJson(JsonValue obj)
        {
            var known = new HashSet<string>(StringComparer.Ordinal)
            {
                "id", "title_localized", "artist", "bpm", "bpm_base", "set", "category",
                "audioPreview", "audioPreviewEnd", "side", "bg", "date", "version", "difficulties", "arc_pinned"
            };
            var extra = new List<KeyValuePair<string, JsonValue>>();
            if (obj != null && obj.Kind == JsonValueKind.Object)
            {
                for (int i = 0; i < obj.ObjectValue.Count; i++)
                {
                    var kv = obj.ObjectValue[i];
                    if (!known.Contains(kv.Key))
                        extra.Add(new KeyValuePair<string, JsonValue>(kv.Key, kv.Value.Clone()));
                }
            }

            string id = obj != null && obj.TryGetProperty("id", out var idVal) ? idVal.AsString(Guid.NewGuid().ToString("N")) : Guid.NewGuid().ToString("N");
            var titleDict = new Dictionary<string, string>(StringComparer.Ordinal);
            if (obj != null && obj.TryGetProperty("title_localized", out var tlVal) && tlVal.Kind == JsonValueKind.Object)
            {
                for (int i = 0; i < tlVal.ObjectValue.Count; i++)
                    titleDict[tlVal.ObjectValue[i].Key] = tlVal.ObjectValue[i].Value.AsString("");
            }
            if (titleDict.Count == 0)
                titleDict["en"] = id;

            var diffs = new List<DifficultyEntry>();
            if (obj != null && obj.TryGetProperty("difficulties", out var diffArr) && diffArr.Kind == JsonValueKind.Array)
            {
                for (int i = 0; i < diffArr.ArrayValue.Count; i++)
                    diffs.Add(DifficultyEntry.FromJson(diffArr.ArrayValue[i]));
            }

            return new SongEntry(
                id: id,
                titleLocalized: titleDict,
                artist: obj != null && obj.TryGetProperty("artist", out var aVal) ? aVal.AsString("Unknown") : "Unknown",
                bpm: obj != null && obj.TryGetProperty("bpm", out var bpmVal) ? bpmVal.AsString("120") : "120",
                bpmBase: obj != null && obj.TryGetProperty("bpm_base", out var bbVal) ? bbVal.AsDouble(120.0) : 120.0,
                set: obj != null && obj.TryGetProperty("set", out var setVal) ? setVal.AsString("base") : "base",
                category: obj != null && obj.TryGetProperty("category", out var catVal) ? catVal.AsString("default") : "default",
                audioPreview: obj != null && obj.TryGetProperty("audioPreview", out var apVal) ? apVal.AsInt(0) : 0,
                audioPreviewEnd: obj != null && obj.TryGetProperty("audioPreviewEnd", out var apeVal) ? apeVal.AsInt(15000) : 15000,
                side: obj != null && obj.TryGetProperty("side", out var sideVal) ? sideVal.AsInt(0) : 0,
                bg: obj != null && obj.TryGetProperty("bg", out var bgVal) ? bgVal.AsString("base_light") : "base_light",
                date: obj != null && obj.TryGetProperty("date", out var dVal) ? dVal.AsLong(0) : 0,
                version: obj != null && obj.TryGetProperty("version", out var vVal) ? vVal.AsString("1.0") : "1.0",
                difficulties: diffs,
                extraFields: extra,
                isPinned: obj != null && obj.TryGetProperty("arc_pinned", out var pinVal) && pinVal.AsBool(false));
        }
    }

    public sealed class PackEntry
    {
        public string Id { get; set; }
        public Dictionary<string, string> NameLocalized { get; set; }
        public Dictionary<string, string> DescriptionLocalized { get; set; }
        public string Category { get; set; }
        public string CustomCoverFileName { get; set; }
        public List<KeyValuePair<string, JsonValue>> ExtraFields { get; }

        public PackEntry(
            string id,
            Dictionary<string, string> nameLocalized,
            Dictionary<string, string> descriptionLocalized = null,
            string category = "default",
            string customCoverFileName = null,
            List<KeyValuePair<string, JsonValue>> extraFields = null)
        {
            Id = id ?? Guid.NewGuid().ToString("N");
            NameLocalized = nameLocalized != null
                ? new Dictionary<string, string>(nameLocalized, StringComparer.Ordinal)
                : new Dictionary<string, string>(StringComparer.Ordinal) { ["en"] = Id };
            DescriptionLocalized = descriptionLocalized != null
                ? new Dictionary<string, string>(descriptionLocalized, StringComparer.Ordinal)
                : new Dictionary<string, string>(StringComparer.Ordinal) { ["en"] = "" };
            Category = category ?? "default";
            CustomCoverFileName = customCoverFileName;
            ExtraFields = extraFields ?? new List<KeyValuePair<string, JsonValue>>();
        }

        public string DisplayName
        {
            get
            {
                if (NameLocalized.TryGetValue("zh-Hans", out var zh) && !string.IsNullOrEmpty(zh)) return zh;
                if (NameLocalized.TryGetValue("en", out var en) && !string.IsNullOrEmpty(en)) return en;
                foreach (var v in NameLocalized.Values)
                    if (!string.IsNullOrEmpty(v)) return v;
                return Id;
            }
        }

        public PackEntry Clone()
        {
            var extraCopy = new List<KeyValuePair<string, JsonValue>>(ExtraFields.Count);
            for (int i = 0; i < ExtraFields.Count; i++)
                extraCopy.Add(new KeyValuePair<string, JsonValue>(ExtraFields[i].Key, ExtraFields[i].Value.Clone()));
            return new PackEntry(Id, NameLocalized, DescriptionLocalized, Category, CustomCoverFileName, extraCopy);
        }

        public JsonValue ToJson()
        {
            var namePairs = SortedStringMap(NameLocalized);
            var descPairs = SortedStringMap(DescriptionLocalized);
            var pairs = new List<KeyValuePair<string, JsonValue>>
            {
                new KeyValuePair<string, JsonValue>("id", JsonValue.FromString(Id)),
                new KeyValuePair<string, JsonValue>("name_localized", JsonValue.FromObject(namePairs)),
                new KeyValuePair<string, JsonValue>("description_localized", JsonValue.FromObject(descPairs)),
                new KeyValuePair<string, JsonValue>("category", JsonValue.FromString(Category))
            };
            if (!string.IsNullOrEmpty(CustomCoverFileName))
                pairs.Add(new KeyValuePair<string, JsonValue>("custom_cover", JsonValue.FromString(CustomCoverFileName)));
            pairs.AddRange(ExtraFields);
            return JsonValue.FromObject(pairs);
        }

        public static PackEntry FromJson(JsonValue obj)
        {
            var known = new HashSet<string>(StringComparer.Ordinal)
            {
                "id", "name_localized", "description_localized", "category", "custom_cover"
            };
            var extra = new List<KeyValuePair<string, JsonValue>>();
            if (obj != null && obj.Kind == JsonValueKind.Object)
            {
                for (int i = 0; i < obj.ObjectValue.Count; i++)
                {
                    var kv = obj.ObjectValue[i];
                    if (!known.Contains(kv.Key))
                        extra.Add(new KeyValuePair<string, JsonValue>(kv.Key, kv.Value.Clone()));
                }
            }
            string id = obj != null && obj.TryGetProperty("id", out var idVal) ? idVal.AsString(Guid.NewGuid().ToString("N")) : Guid.NewGuid().ToString("N");
            var nameDict = ReadStringMap(obj, "name_localized", id);
            var descDict = ReadStringMap(obj, "description_localized", "");
            return new PackEntry(
                id: id,
                nameLocalized: nameDict,
                descriptionLocalized: descDict,
                category: obj != null && obj.TryGetProperty("category", out var catVal) ? catVal.AsString("default") : "default",
                customCoverFileName: obj != null && obj.TryGetProperty("custom_cover", out var covVal) ? covVal.AsString(null) : null,
                extraFields: extra);
        }

        private static List<KeyValuePair<string, JsonValue>> SortedStringMap(Dictionary<string, string> map)
        {
            var keys = new List<string>(map.Keys);
            keys.Sort(StringComparer.Ordinal);
            var pairs = new List<KeyValuePair<string, JsonValue>>(keys.Count);
            for (int i = 0; i < keys.Count; i++)
                pairs.Add(new KeyValuePair<string, JsonValue>(keys[i], JsonValue.FromString(map[keys[i]] ?? "")));
            return pairs;
        }

        private static Dictionary<string, string> ReadStringMap(JsonValue obj, string key, string fallbackEn)
        {
            var dict = new Dictionary<string, string>(StringComparer.Ordinal);
            if (obj != null && obj.TryGetProperty(key, out var mapVal) && mapVal.Kind == JsonValueKind.Object)
            {
                for (int i = 0; i < mapVal.ObjectValue.Count; i++)
                    dict[mapVal.ObjectValue[i].Key] = mapVal.ObjectValue[i].Value.AsString("");
            }
            if (dict.Count == 0)
                dict["en"] = fallbackEn;
            return dict;
        }
    }

    public sealed class CategoryEntry
    {
        public string Id { get; set; }
        public string Title { get; set; }
        public int SortOrder { get; set; }

        public CategoryEntry(string id, string title, int sortOrder = 0)
        {
            Id = id ?? Guid.NewGuid().ToString("N");
            Title = title ?? "Category";
            SortOrder = sortOrder;
        }

        public CategoryEntry Clone() => new CategoryEntry(Id, Title, SortOrder);

        public JsonValue ToJson()
        {
            return JsonValue.FromObject(new List<KeyValuePair<string, JsonValue>>
            {
                new KeyValuePair<string, JsonValue>("id", JsonValue.FromString(Id)),
                new KeyValuePair<string, JsonValue>("title", JsonValue.FromString(Title)),
                new KeyValuePair<string, JsonValue>("sortOrder", JsonValue.FromInt(SortOrder))
            });
        }

        public static CategoryEntry FromJson(JsonValue obj)
        {
            return new CategoryEntry(
                id: obj != null && obj.TryGetProperty("id", out var idVal) ? idVal.AsString(Guid.NewGuid().ToString("N")) : Guid.NewGuid().ToString("N"),
                title: obj != null && obj.TryGetProperty("title", out var tVal) ? tVal.AsString("Category") : "Category",
                sortOrder: obj != null && obj.TryGetProperty("sortOrder", out var soVal) ? soVal.AsInt(0) : 0);
        }
    }

    public sealed class SonglistDocument
    {
        public List<SongEntry> Songs { get; set; }

        public SonglistDocument(List<SongEntry> songs = null)
        {
            Songs = songs ?? new List<SongEntry>();
        }

        public SonglistDocument Clone()
        {
            var copy = new List<SongEntry>(Songs.Count);
            for (int i = 0; i < Songs.Count; i++)
                copy.Add(Songs[i].Clone());
            return new SonglistDocument(copy);
        }

        public byte[] SerializeFourSpaceUtf8()
        {
            var songValues = new List<JsonValue>(Songs.Count);
            for (int i = 0; i < Songs.Count; i++)
                songValues.Add(Songs[i].ToJson());
            var root = JsonValue.FromObject(new List<KeyValuePair<string, JsonValue>>
            {
                new KeyValuePair<string, JsonValue>("songs", JsonValue.FromArray(songValues))
            });
            return FourSpaceJsonSerializer.SerializeUtf8Bytes(root);
        }

        public static SonglistDocument Parse(byte[] utf8Bytes)
        {
            var root = JsonValue.Parse(utf8Bytes);
            var songs = new List<SongEntry>();
            if (root.Kind == JsonValueKind.Object && root.TryGetProperty("songs", out var arr) && arr.Kind == JsonValueKind.Array)
            {
                for (int i = 0; i < arr.ArrayValue.Count; i++)
                    songs.Add(SongEntry.FromJson(arr.ArrayValue[i]));
            }
            return new SonglistDocument(songs);
        }
    }

    public sealed class PacklistDocument
    {
        public List<PackEntry> Packs { get; set; }
        public List<CategoryEntry> Categories { get; set; }

        public PacklistDocument(List<PackEntry> packs = null, List<CategoryEntry> categories = null)
        {
            Packs = packs ?? new List<PackEntry>();
            Categories = categories ?? new List<CategoryEntry>();
        }

        public PacklistDocument Clone()
        {
            var pCopy = new List<PackEntry>(Packs.Count);
            for (int i = 0; i < Packs.Count; i++) pCopy.Add(Packs[i].Clone());
            var cCopy = new List<CategoryEntry>(Categories.Count);
            for (int i = 0; i < Categories.Count; i++) cCopy.Add(Categories[i].Clone());
            return new PacklistDocument(pCopy, cCopy);
        }

        public byte[] SerializeFourSpaceUtf8()
        {
            var packValues = new List<JsonValue>(Packs.Count);
            for (int i = 0; i < Packs.Count; i++) packValues.Add(Packs[i].ToJson());
            var catValues = new List<JsonValue>(Categories.Count);
            for (int i = 0; i < Categories.Count; i++) catValues.Add(Categories[i].ToJson());

            var root = JsonValue.FromObject(new List<KeyValuePair<string, JsonValue>>
            {
                new KeyValuePair<string, JsonValue>("packs", JsonValue.FromArray(packValues)),
                new KeyValuePair<string, JsonValue>("categories", JsonValue.FromArray(catValues))
            });
            return FourSpaceJsonSerializer.SerializeUtf8Bytes(root);
        }

        public static PacklistDocument Parse(byte[] utf8Bytes)
        {
            var root = JsonValue.Parse(utf8Bytes);
            var packs = new List<PackEntry>();
            var cats = new List<CategoryEntry>();
            if (root.Kind == JsonValueKind.Object)
            {
                if (root.TryGetProperty("packs", out var pArr) && pArr.Kind == JsonValueKind.Array)
                {
                    for (int i = 0; i < pArr.ArrayValue.Count; i++)
                        packs.Add(PackEntry.FromJson(pArr.ArrayValue[i]));
                }
                if (root.TryGetProperty("categories", out var cArr) && cArr.Kind == JsonValueKind.Array)
                {
                    for (int i = 0; i < cArr.ArrayValue.Count; i++)
                        cats.Add(CategoryEntry.FromJson(cArr.ArrayValue[i]));
                }
            }
            return new PacklistDocument(packs, cats);
        }
    }
}
