// The inbox CLR on Windows 7 RTM cannot load System.Text.Json. Keep the same
// node API at the boundary, including JSON null, exact scalar types and ISO
// dates as strings. Never interpret type metadata from packages or peers.
using System.Collections;
using System.Globalization;
using System.IO;
using System.Text.Json.Nodes;
using Newtonsoft.Json.Linq;
using JsonNet = Newtonsoft.Json;

namespace System.Text.Json
{
    internal sealed class JsonException : Exception
    {
        internal JsonException() { }
        internal JsonException(Exception inner) : base("Некорректный JSON.", inner) { }
    }

    internal enum JsonNamingPolicy { CamelCase }

    internal sealed class JsonSerializerOptions
    {
        internal bool WriteIndented { get; set; }
        internal bool PropertyNameCaseInsensitive { get; set; }
        internal JsonNamingPolicy? PropertyNamingPolicy { get; set; }
    }

    internal static class JsonSerializer
    {
        private static JsonNet.JsonSerializerSettings Settings(JsonSerializerOptions? options) => new()
        {
            TypeNameHandling = JsonNet.TypeNameHandling.None,
            MetadataPropertyHandling = JsonNet.MetadataPropertyHandling.Ignore,
            DateParseHandling = JsonNet.DateParseHandling.None,
            Culture = CultureInfo.InvariantCulture,
            MaxDepth = 64,
            CheckAdditionalContent = true,
            Formatting = options?.WriteIndented == true ? JsonNet.Formatting.Indented : JsonNet.Formatting.None,
            ContractResolver = options?.PropertyNamingPolicy == JsonNamingPolicy.CamelCase
                ? new JsonNet.Serialization.CamelCasePropertyNamesContractResolver() : null,
            Converters = { new NodeConverter() }
        };

        private sealed class NodeConverter : JsonNet.JsonConverter
        {
            public override bool CanConvert(Type type) => typeof(JsonNode).IsAssignableFrom(type);
            public override void WriteJson(JsonNet.JsonWriter writer, object? value, JsonNet.JsonSerializer serializer) =>
                ((JsonNode)value!).Token.WriteTo(writer);
            public override object? ReadJson(JsonNet.JsonReader reader, Type type, object? existing, JsonNet.JsonSerializer serializer) =>
                JsonNode.Wrap(JToken.ReadFrom(reader));
        }

        internal static string Serialize<T>(T value, JsonSerializerOptions? options = null)
        {
            try { return JsonNet.JsonConvert.SerializeObject(value, Settings(options)); }
            catch (JsonNet.JsonException e) { throw new JsonException(e); }
        }

        internal static JsonNode? SerializeToNode<T>(T value, JsonSerializerOptions? options = null) =>
            JsonNode.Parse(Serialize(value, options));

        internal static T? Deserialize<T>(string text, JsonSerializerOptions? options = null)
        {
            if (string.IsNullOrWhiteSpace(text)) throw new JsonException();
            try { return JsonNet.JsonConvert.DeserializeObject<T>(text, Settings(options)); }
            catch (JsonNet.JsonException e) { throw new JsonException(e); }
        }
    }
}

namespace System.Text.Json.Nodes
{
    internal abstract class JsonNode
    {
        internal JToken Token { get; }
        protected JsonNode(JToken token)
        {
            Token = token;
            token.AddAnnotation(this);
        }

        internal static JsonNode? Wrap(JToken? value)
        {
            if (value is null || value.Type == JTokenType.Null) return null;
            // JToken may clone an already-parented child when it is inserted
            // elsewhere. Never return the wrapper of the original in that case.
            if (value.Annotation<JsonNode>() is { } existing)
            {
                if (ReferenceEquals(value, existing.Token)) return existing;
                value.RemoveAnnotations<JsonNode>();
            }
            return value switch
            {
                JObject obj => new JsonObject(obj),
                JArray array => new JsonArray(array),
                JValue scalar when scalar.Type is JTokenType.String or JTokenType.Boolean or JTokenType.Integer or JTokenType.Float
                    => new JsonValue(scalar),
                _ => throw new JsonException()
            };
        }

        internal static JsonNode? Parse(string text) => Wrap(JsonSerializer.Deserialize<JToken>(text));
        internal static JsonNode? Parse(byte[] bytes) => Parse(new UTF8Encoding(false, true).GetString(bytes));
        internal static JsonNode? Parse(Stream stream)
        {
            using var reader = new StreamReader(stream, new UTF8Encoding(false, true));
            return Parse(reader.ReadToEnd());
        }

        public JsonNode? this[string key]
        {
            get => Wrap(AsObject().Token[key]);
            set => AsObject().Token[key] = value?.Token;
        }

        public JsonNode? this[int index]
        {
            get => Wrap(AsArray().Token[index]);
            set => AsArray().Token[index] = value?.Token;
        }

        internal JsonObject AsObject() => this as JsonObject ?? throw new InvalidOperationException("Ожидался объект JSON.");
        internal JsonArray AsArray() => this as JsonArray ?? throw new InvalidOperationException("Ожидался массив JSON.");
        internal T GetValue<T>() => this is JsonValue scalar && scalar.TryGetValue<T>(out var value)
            ? value : throw new InvalidOperationException("Неверный тип значения JSON.");
        internal T? Deserialize<T>(JsonSerializerOptions? options = null) => JsonSerializer.Deserialize<T>(ToJsonString(), options);
        internal JsonNode DeepClone() => Wrap(Token.DeepClone(new JsonNet.Linq.JsonCloneSettings { CopyAnnotations = false }))!;
        internal string ToJsonString(JsonSerializerOptions? options = null) =>
            Token.ToString(options?.WriteIndented == true ? JsonNet.Formatting.Indented : JsonNet.Formatting.None);

        // The conflict winner and conflict ID depend on the UTF-8 bytes.
        // Match System.Text.Json's default escaping, including non-ASCII text,
        // HTML-sensitive characters and both halves of a surrogate pair.
        internal string CanonicalJson()
        {
            var raw = ToJsonString();
            var result = new StringBuilder(raw.Length);
            bool quoted = false;
            for (int i = 0; i < raw.Length; i++)
            {
                char c = raw[i];
                if (c == '"')
                {
                    quoted = !quoted;
                    result.Append(c);
                }
                else if (c == '\\')
                {
                    char escape = raw[++i];
                    if (escape == '"') result.Append("\\u0022");
                    else if (escape == 'u')
                    {
                        result.Append("\\u").Append(raw.Substring(i + 1, 4).ToUpperInvariant());
                        i += 4;
                    }
                    else result.Append('\\').Append(escape);
                }
                else if (quoted && (c > '~' || c is '<' or '>' or '&' or '\'' or '+' or (char)96))
                    result.Append("\\u").Append(((int)c).ToString("X4", CultureInfo.InvariantCulture));
                else result.Append(c);
            }
            return result.ToString();
        }
        public override string ToString() => Token.Type == JTokenType.String ? Token.ToString() : ToJsonString();

        public static implicit operator JsonNode?(string? value) => value is null ? null : JsonValue.Create(value);
        public static implicit operator JsonNode(bool value) => JsonValue.Create(value);
        public static implicit operator JsonNode(int value) => JsonValue.Create(value);
        public static implicit operator JsonNode(uint value) => JsonValue.Create(value);
        public static implicit operator JsonNode(long value) => JsonValue.Create(value);
        public static implicit operator JsonNode(double value) => JsonValue.Create(value);
    }

    internal sealed class JsonObject(JObject obj) : JsonNode(obj), IEnumerable<KeyValuePair<string, JsonNode?>>
    {
        internal JsonObject() : this(new JObject()) { }
        internal JsonObject(IEnumerable<KeyValuePair<string, JsonNode?>> items) : this()
        {
            foreach (var item in items) this[item.Key] = item.Value;
        }
        internal int Count => obj.Count;
        internal bool ContainsKey(string key) => obj.ContainsKey(key);
        internal bool Remove(string key) => obj.Remove(key);
        public IEnumerator<KeyValuePair<string, JsonNode?>> GetEnumerator() =>
            obj.Properties().Select(p => new KeyValuePair<string, JsonNode?>(p.Name, Wrap(p.Value))).GetEnumerator();
        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
    }

    internal sealed class JsonArray(JArray array) : JsonNode(array), IEnumerable<JsonNode?>
    {
        internal JsonArray(params JsonNode?[] items) : this(new JArray())
        {
            foreach (var item in items) Add(item);
        }
        internal int Count => array.Count;
        internal void Add(JsonNode? value) => array.Add(value?.Token ?? JValue.CreateNull());
        internal void Insert(int index, JsonNode? value) => array.Insert(index, value?.Token ?? JValue.CreateNull());
        internal void RemoveAt(int index) => array.RemoveAt(index);
        internal int IndexOf(JsonNode value) => array.IndexOf(value.Token);
        internal bool Remove(JsonNode? value)
        {
            var token = value?.Token ?? array.FirstOrDefault(item => item.Type == JTokenType.Null);
            return token is not null && array.Remove(token);
        }
        internal void Clear() => array.Clear();
        public IEnumerator<JsonNode?> GetEnumerator() => array.Select(Wrap).GetEnumerator();
        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
    }

    internal sealed class JsonValue(JValue scalar) : JsonNode(scalar)
    {
        internal static JsonValue Create<T>(T value) => new(new JValue(value));

        internal bool TryGetValue<T>(out T value)
        {
            value = default!;
            if (scalar.Value is T exact) { value = exact; return true; }
            if (scalar.Type != JTokenType.Integer ||
                (typeof(T) != typeof(int) && typeof(T) != typeof(uint) && typeof(T) != typeof(long) && typeof(T) != typeof(double)))
                return false;
            try { value = (T)Convert.ChangeType(scalar.Value!, typeof(T), CultureInfo.InvariantCulture); return true; }
            catch (Exception e) when (e is OverflowException or InvalidCastException) { return false; }
        }
    }
}

namespace System.Net.Http.Json
{
    using System.Text;
    using System.Text.Json;

    internal static class JsonContent
    {
        internal static HttpContent Create<T>(T value) =>
            new StringContent(JsonSerializer.Serialize(value), Encoding.UTF8, "application/json");
        internal static async Task<T?> ReadFromJsonAsync<T>(this HttpContent content) =>
            JsonSerializer.Deserialize<T>(await content.ReadAsStringAsync().ConfigureAwait(false));
    }
}
