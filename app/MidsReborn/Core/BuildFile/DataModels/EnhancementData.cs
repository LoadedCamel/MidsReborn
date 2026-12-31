using Newtonsoft.Json;

namespace Mids_Reborn.Core.BuildFile.DataModels
{
    [JsonConverter(typeof(EnhancementDataConverter))]
    public class EnhancementData
    {
        public string EnhancementKey { get; set; } = "";

        public string Uid { get; set; } = "";

        public string Grade { get; set; } = "None";

        public int IoLevel { get; set; } = 1;

        public string RelativeLevel { get; set; } = "Even";

        public bool Obtained { get; set; } = false;
        public string AcquisitionRoute { get; set; } = "";
        public int? AcquisitionRecipeLevel { get; set; }

        [JsonIgnore]
        public string LegacyDisplayName { get; set; } = "";
    }
}
