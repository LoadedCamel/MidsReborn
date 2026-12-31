using System;
using Mids_Reborn.Core.BuildFile.DataModels;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace Mids_Reborn.Core.BuildFile
{
    public class EnhancementDataConverter : JsonConverter
    {
        public override void WriteJson(JsonWriter writer, object? value, JsonSerializer serializer)
        {
            if (value is not EnhancementData eData) return;

            var jsonObject = new JObject
            {
                { "EnhancementKey", eData.EnhancementKey },
                { "Uid", eData.Uid },
                { "Grade", eData.Grade },
                { "IoLevel", eData.IoLevel },
                { "RelativeLevel", eData.RelativeLevel },
                { "Obtained", eData.Obtained }
            };

            if (!string.IsNullOrEmpty(eData.AcquisitionRoute))
                jsonObject["AcquisitionRoute"] = eData.AcquisitionRoute;
            if (eData.AcquisitionRecipeLevel.HasValue)
                jsonObject["AcquisitionRecipeLevel"] = eData.AcquisitionRecipeLevel.Value;

            jsonObject.WriteTo(writer);
        }

        public override object? ReadJson(JsonReader reader, Type objectType, object? existingValue, JsonSerializer serializer)
        {
            // Handle null JSON token, which signifies no data to load for this slot
            if (reader.TokenType == JsonToken.Null)
            {
                return null; // Return null to indicate no enhancement data
            }

            var jsonObject = JObject.Load(reader);
            var enhancementData = new EnhancementData();

            if (jsonObject.TryGetValue("EnhancementKey", out var enhancementKeyValue))
            {
                enhancementData.EnhancementKey = enhancementKeyValue.ToObject<string>() ?? string.Empty;
            }

            if (jsonObject.TryGetValue("Enhancement", out var enhancementValue))
            {
                enhancementData.LegacyDisplayName = enhancementValue.ToObject<string>() ?? string.Empty;
            }

            // Older MBD files saved only the "Enhancement" display text. Keep it
            // intact for provider-aware compatibility resolution; resolving it
            // against the current database here can lose the historical identity.
            if (jsonObject.TryGetValue("Uid", out var uidValue))
            {
                enhancementData.Uid = uidValue.ToObject<string>() ?? throw new InvalidOperationException();
            }

            if (jsonObject.TryGetValue("Grade", out var gradeValue))
            {
                enhancementData.Grade = gradeValue.ToObject<string>() ?? throw new InvalidOperationException();
            }

            if (jsonObject.TryGetValue("IoLevel", out var ioLevelValue))
            {
                enhancementData.IoLevel = ioLevelValue.ToObject<int>();
            }

            if (jsonObject.TryGetValue("RelativeLevel", out var relativeLevelValue))
            {
                enhancementData.RelativeLevel = relativeLevelValue.ToObject<string>() ?? throw new InvalidOperationException();
            }

            if (jsonObject.TryGetValue("Obtained", out var obtainedValue))
            {
                enhancementData.Obtained = obtainedValue.ToObject<bool>();
            }

            enhancementData.AcquisitionRoute = jsonObject.Value<string>("AcquisitionRoute") ?? "";
            enhancementData.AcquisitionRecipeLevel = jsonObject.Value<int?>("AcquisitionRecipeLevel");
            return enhancementData;
        }

        public override bool CanConvert(Type objectType)
        {
            return objectType == typeof(EnhancementData);
        }
    }
}
