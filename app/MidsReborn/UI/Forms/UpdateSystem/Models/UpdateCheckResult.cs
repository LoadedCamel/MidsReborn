namespace Mids_Reborn.UI.Forms.UpdateSystem.Models
{
    public class UpdateCheckResult
    {
        public string SignedManifestJson { get; set; } = string.Empty;
        public List<UpdateComponent> Components { get; } = [];
    }

    public sealed class UpdateComponent
    {
        public required string Id { get; init; }
        public required string DisplayName { get; init; }
        public string? CurrentVersion { get; init; }
        public required ManifestEntry Manifest { get; init; }
        public bool Selected { get; set; } = true;
        public bool IsApplication => Manifest.Type == Mids_Reborn.Core.Utils.PatchType.Application;
    }
}
