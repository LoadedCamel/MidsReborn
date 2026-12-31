using Mids_Reborn.Core.Utils;
using MidsReborn.Data;

namespace Mids_Reborn.UI.Forms.UpdateSystem.Models
{
    public class ManifestEntry(PatchType? type = null, string? name = null, string? version = null, string? file = null)
    {
        public PatchType? Type { get; set; } = type;

        public string? Name { get; set; } = name;
        public string? Version { get; set; } = version;
        public string? File { get; set; } = file;
        public ProviderId Provider { get; set; }
    }
}
