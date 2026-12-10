using System;
using System.Collections.Generic;
using System.IO;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace ZtreamerBot;

public partial class Utilities
{
    /// <summary>
    /// Parses a message as a JSON object. Returns null (and logs) when it isn't one.
    /// </summary>
    public static JObject TryParseObject(string json)
    {
        if (string.IsNullOrWhiteSpace(json))
            return null;
        try
        {
            // Dates stay strings: by default Json.NET turns ISO 8601 text into DateTime values.
            using (var reader = new JsonTextReader(new StringReader(json)) { DateParseHandling = DateParseHandling.None })
            {
                JToken token = JToken.ReadFrom(reader);
                if (reader.Read())
                    throw new JsonReaderException("Additional text after the JSON value.");
                return token as JObject;
            }
        }
        catch (JsonException ex)
        {
            Log($"Message is not valid JSON: {ex.Message}\nMessage: {json}", LogLevel.Debug);
            return null;
        }
    }

    /// <summary>
    /// Serializes a payload as compact JSON. A string is taken to already be JSON.
    /// </summary>
    public static string ToJson(object payload)
    {
        switch (payload)
        {
            case null:
                return null;
            case string s:
                return s;
            case JToken token:
                return token.ToString(Formatting.None);
            default:
                return JsonConvert.SerializeObject(payload, Formatting.None);
        }
    }

    /// <summary>
    /// Turns a payload into a JObject so fields can be added to it. Returns null for anything
    /// that isn't a JSON object (an array, a number, invalid JSON).
    /// </summary>
    public static JObject ToJObject(object payload)
    {
        switch (payload)
        {
            case null:
                return null;
            case JObject obj:
                return (JObject)obj.DeepClone();
            case string s:
                return TryParseObject(s);
            default:
                try
                {
                    return JToken.FromObject(payload) as JObject;
                }
                catch (Exception ex)
                {
                    Log($"Couldn't turn the payload into JSON: {ex.Message}", LogLevel.Error);
                    return null;
                }
        }
    }

    /// <summary>
    /// Converts JSON into plain CLR values (Dictionary, List, string, double, bool, null) that
    /// MoonSharp turns into Lua tables and values, nested objects and arrays included.
    /// </summary>
    public static object ToPlainValue(JToken token)
    {
        if (token == null)
            return null;
        switch (token.Type)
        {
            case JTokenType.Object:
                var dict = new Dictionary<string, object>();
                foreach (JProperty prop in ((JObject)token).Properties())
                    dict[prop.Name] = ToPlainValue(prop.Value);
                return dict;
            case JTokenType.Array:
                var list = new List<object>();
                foreach (JToken item in (JArray)token)
                    list.Add(ToPlainValue(item));
                return list;
            case JTokenType.Integer:
            case JTokenType.Float:
                return token.Value<double>();
            case JTokenType.Boolean:
                return token.Value<bool>();
            case JTokenType.Null:
            case JTokenType.Undefined:
                return null;
            default:
                return token.ToString();
        }
    }
}
