using System.Buffers.Binary;
using System.Drawing.Imaging;
using System.Globalization;
using System.Text.Json;
using Microsoft.Web.WebView2.Core;
using Mids_Reborn.Core;
using Mids_Reborn.Core.Base.Data_Classes;
using Mids_Reborn.Core.DatabaseSessions;
using Mids_Reborn.Core.Omni;
using Mids_Reborn.UI.Forms.OptionsMenuItems.DbEditor;
using MidsReborn.Data;

namespace Mids_Reborn.UI.Forms.OptionsMenuItems.DbEditor.DatabasePackageEditor;

public sealed partial class frmDatabasePackageEditorPreview
{
    private const int BrowserResultLimit = 300;
    private const int RuntimeEditorIconPixels = 64;
    private static readonly JsonSerializerOptions MessageJson = new(JsonSerializerDefaults.Web);
    private static readonly HashSet<string> RuntimeImageSections = new(StringComparer.OrdinalIgnoreCase)
    {
        "archetypes", "powersets", "powers", "enhancements", "sets", "assets"
    };

    private async void OnWebMessageReceived(object? sender, CoreWebView2WebMessageReceivedEventArgs e)
    {
        try
        {
            using var message = JsonDocument.Parse(e.WebMessageAsJson);
            var root = message.RootElement;
            var type = ReadString(root, "type");
            var section = ReadString(root, "section");
            var query = ReadString(root, "query");
            var id = ReadString(root, "id");
            var filters = ReadStringArray(root, "filters");
            var offset = root.TryGetProperty("offset", out var offsetValue) && offsetValue.TryGetInt32(out var parsedOffset)
                ? Math.Max(0, parsedOffset)
                : 0;
            var requestId = root.TryGetProperty("requestId", out var requestValue) && requestValue.TryGetInt64(out var parsed)
                ? parsed
                : 0;

            string response;
            if (type == "ready")
            {
                response = Serialize(BuildHostContextMessage());
            }
            else if (type == "updateRecord")
            {
                response = await UpdateRecordAsync(root, requestId);
            }
            else if (type == "mutateRecord")
            {
                response = await MutateRecordAsync(root, requestId);
            }
            else if (type == "saveDatabase")
            {
                response = await SaveDatabaseAsync(requestId, false);
            }
            else if (type == "saveDatabaseAs")
            {
                response = await SaveDatabaseAsync(requestId, true);
            }
            else if (type == "restorePrevious")
            {
                response = await RestorePreviousDatabaseAsync(requestId);
            }
            else if (type == "openUtility")
            {
                response = OpenUtility(section, requestId);
            }
            else if (type == "openHelp")
            {
                response = OpenEditorHelp(section, requestId);
            }
            else if (type == "closeEditor")
            {
                response = CloseEditor(requestId);
            }
            else if (type == "importAsset")
            {
                response = await ImportAssetAsync(ReadString(root, "id"), requestId);
            }
            else if (type == "addTranslation")
            {
                response = await AddTranslationAsync(root, requestId);
            }
            else if (type == "deleteTranslation")
            {
                response = await DeleteTranslationAsync(ReadString(root, "id"), requestId);
            }
            else
            {
                response = await Task.Run(() => type switch
                {
                    "loadSection" => BuildSectionMessage(section, query, requestId, filters, offset),
                    "loadRecord" => BuildRecordMessage(section, id, requestId),
                    "validate" => BuildValidationMessage(requestId),
                    _ => Serialize(new
                    {
                        type = "bridgeError",
                        requestId,
                        message = $"Unsupported editor request '{type}'."
                    })
                });
            }

            if (!IsDisposed)
                PostMessageJson(response);
        }
        catch (Exception ex)
        {
            if (!IsDisposed)
            {
                PostMessage(new
                {
                    type = "bridgeError",
                    requestId = 0,
                    message = ex.Message
                });
            }
        }
    }

    private static string ReadString(JsonElement element, string propertyName) =>
        element.TryGetProperty(propertyName, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString() ?? string.Empty
            : string.Empty;

    private static string[] ReadStringArray(JsonElement element, string propertyName) =>
        element.TryGetProperty(propertyName, out var value) && value.ValueKind == JsonValueKind.Array
            ? value.EnumerateArray()
                .Where(item => item.ValueKind == JsonValueKind.String)
                .Select(item => item.GetString() ?? string.Empty)
                .Where(item => item.Length > 0)
                .ToArray()
            : [];

    private void PostMessage(object payload) => PostMessageJson(Serialize(payload));

    private void PostMessageJson(string payload)
    {
        _webView.CoreWebView2?.PostWebMessageAsJson(payload);
    }

    private void OnWebResourceRequested(object? sender, CoreWebView2WebResourceRequestedEventArgs e)
    {
        if (_webView.CoreWebView2 is not { } web ||
            !TryReadRuntimeImageRequest(e.Request.Uri, out var section, out var id))
        {
            return;
        }

        try
        {
            var image = BuildRuntimeImagePng(section, id);
            e.Response = image is null
                ? web.Environment.CreateWebResourceResponse(Stream.Null, 404, "Not Found", "Cache-Control: no-store")
                : web.Environment.CreateWebResourceResponse(
                    new MemoryStream(image, writable: false),
                    200,
                    "OK",
                    "Content-Type: image/png\r\nCache-Control: no-store");
        }
        catch
        {
            e.Response = web.Environment.CreateWebResourceResponse(Stream.Null, 404, "Not Found", "Cache-Control: no-store");
        }
    }

    internal static bool TryReadRuntimeImageRequest(string? value, out string section, out int id)
    {
        section = string.Empty;
        id = -1;
        if (!Uri.TryCreate(value, UriKind.Absolute, out var uri) ||
            !uri.Scheme.Equals(RuntimeImageOrigin.Scheme, StringComparison.OrdinalIgnoreCase) ||
            !uri.Host.Equals(RuntimeImageOrigin.Host, StringComparison.OrdinalIgnoreCase) ||
            !uri.IsDefaultPort ||
            uri.UserInfo.Length != 0)
        {
            return false;
        }

        var parts = uri.AbsolutePath.Split('/', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length != 3 || !parts[0].Equals("runtime-image", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        section = parts[1].ToLowerInvariant();
        return RuntimeImageSections.Contains(section) &&
               int.TryParse(Path.GetFileNameWithoutExtension(parts[2]), NumberStyles.None,
                   CultureInfo.InvariantCulture, out id) &&
               id >= 0;
    }

    internal static byte[]? BuildRuntimeImagePng(string section, int id)
    {
        if (section.Equals("assets", StringComparison.OrdinalIgnoreCase))
        {
            var paths = AssetManager.CurrentSession.IndexedImagePaths;
            if (id < 0 || id >= paths.Count || !File.Exists(paths[id]) ||
                !Path.GetExtension(paths[id]).Equals(".png", StringComparison.OrdinalIgnoreCase))
            {
                return null;
            }

            return File.ReadAllBytes(paths[id]);
        }

        var database = DatabaseAPI.Database;
        return section.ToLowerInvariant() switch
        {
            "archetypes" => ReadIndexedPng(AssetManager.ResolveArchetypeImagePath(
                ItemAt(database.Classes ?? [], id, "archetype").ClassName)),
            "powersets" => BuildPowersetIconPng(ItemAt(database.Powersets, id, "powerset")),
            "powers" => ReadIndexedPng(AssetManager.ResolveNamedPowerImagePath(
                ItemAt(database.Power, id, "power").IconName)),
            "enhancements" => BuildEnhancementIconPng(ItemAt(database.Enhancements, id, "enhancement")),
            "sets" => BuildEnhancementSetIconPng(id),
            _ => null
        };
    }

    private static byte[]? BuildPowersetIconPng(IPowerset powerset)
    {
        var imagePath = AssetManager.ResolvePowersetImagePath(powerset.ImageName);
        if (!IsIndexedPng(imagePath))
        {
            return null;
        }

        using var image = new Bitmap(imagePath!);
        return RenderComposedIcon((graphics, bounds) =>
            DbEditorIconLayout.DrawPowersetIcon(graphics, image, bounds, powerset.SetType));
    }

    private static byte[]? BuildEnhancementIconPng(IEnhancement enhancement)
    {
        var imagePath = AssetManager.ResolveNamedEnhancementImagePath(enhancement.Image);
        return RenderComposedIcon(
            (graphics, bounds) => AssetManager.TryDrawNamedEnhancementAt(graphics, bounds, enhancement),
            imagePath);
    }

    private static byte[]? BuildEnhancementSetIconPng(int setId)
    {
        var enhancementSet = ItemAt(DatabaseAPI.Database.EnhancementSets, setId, "enhancement set");
        var imagePath = AssetManager.ResolveEnhancementSetImagePath(enhancementSet.Image);
        return RenderComposedIcon(
            (graphics, bounds) => AssetManager.DrawEnhancementSet(graphics, bounds, setId),
            imagePath);
    }

    private static byte[]? RenderComposedIcon(Action<Graphics, Rectangle> draw, string? fallbackPath = null)
    {
        using var bitmap = new Bitmap(
            RuntimeEditorIconPixels,
            RuntimeEditorIconPixels,
            PixelFormat.Format32bppArgb);
        using (var graphics = Graphics.FromImage(bitmap))
        {
            graphics.Clear(Color.Transparent);
            draw(graphics, new Rectangle(0, 0, bitmap.Width, bitmap.Height));
        }

        if (!HasVisiblePixels(bitmap))
        {
            return ReadIndexedPng(fallbackPath);
        }

        using var stream = new MemoryStream();
        bitmap.Save(stream, ImageFormat.Png);
        return stream.ToArray();
    }

    private static bool HasVisiblePixels(Bitmap bitmap)
    {
        for (var y = 0; y < bitmap.Height; y++)
        {
            for (var x = 0; x < bitmap.Width; x++)
            {
                if (bitmap.GetPixel(x, y).A > 0)
                {
                    return true;
                }
            }
        }

        return false;
    }

    private static byte[]? ReadIndexedPng(string? path) =>
        IsIndexedPng(path)
            ? File.ReadAllBytes(path!)
            : null;

    private static bool IsIndexedPng(string? path) =>
        !string.IsNullOrWhiteSpace(path) &&
        File.Exists(path) &&
        Path.GetExtension(path).Equals(".png", StringComparison.OrdinalIgnoreCase);

    internal object BuildHostContextMessage()
    {
        var session = DatabaseSessionManager.Instance.Current;
        var sourceIsCustom = session.TrustKind == DatabaseTrustKind.CustomUnsigned ||
                             session.DatabaseId.StartsWith("custom:", StringComparison.OrdinalIgnoreCase);
        var hasUnsavedDraft = _editSession?.IsDirty == true;
        return new
        {
            type = "hostContext",
            name = DatabaseAPI.DatabaseName,
            subtitle = sourceIsCustom
                ? "Custom database · Editable"
                : hasUnsavedDraft
                    ? "Unsaved provider edits · Current database unchanged until saved"
                    : "Provider database · Save & Close updates this database",
            canAuthor = true,
            sourceIsCustom,
            hasUnsavedDraft,
            canRestorePrevious = CanRestorePreviousDatabase(),
            schema = session.Manifest.SchemaVersion,
            version = session.Version
        };
    }

    private static bool CanRestorePreviousDatabase()
    {
        var session = DatabaseSessionManager.Instance.Current;
        if (session.TrustKind != DatabaseTrustKind.CustomUnsigned &&
            !session.DatabaseId.StartsWith("custom:", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        return File.Exists(Path.Combine(
            Path.GetDirectoryName(session.PackagePath) ?? string.Empty,
            ".previous",
            Path.GetFileName(session.PackagePath)));
    }

    private async Task<bool> EnsureEditSessionAsync()
    {
        if (_editSession is not null)
        {
            return true;
        }

        try
        {
            UseWaitCursor = true;
            _editSession = await LocalDatabaseEditSession.BeginAsync();
            _editorContext = LocalDatabaseEditorContext.Begin(_editSession);
            _editSession.CompleteEditorInitialization();
            return true;
        }
        catch (Exception ex)
        {
            _editorContext?.Dispose();
            _editorContext = null;
            _editSession?.Dispose();
            _editSession = null;
            MessageBox.Show(this, ex.Message, "Could not prepare Database Editor",
                MessageBoxButtons.OK, MessageBoxIcon.Error);
            return false;
        }
        finally
        {
            UseWaitCursor = false;
        }
    }

    private string OpenUtility(string section, long requestId)
    {
        Form? utility = section switch
        {
            "queries" => new frmDbQueries(),
            "diff" => new frmDbDiff(),
            _ => null
        };

        if (utility is null)
        {
            return Serialize(new { type = "actionResult", requestId, section, changed = false,
                message = $"Unknown database utility '{section}'." });
        }

        using (utility)
        {
            utility.StartPosition = FormStartPosition.CenterParent;
            utility.ShowDialog(this);
        }

        return Serialize(new { type = "actionResult", requestId, section, changed = false,
            message = section == "queries" ? "Database query window closed." : "Database comparison window closed." });
    }

    private string OpenEditorHelp(string section, long requestId)
    {
        var topic = section is "overview" or "database-effects" or "database-translations"
            ? section
            : "database-editor";
        SupportSites.OpenGuide(this, topic);
        return Serialize(new
        {
            type = "actionResult",
            requestId,
            section = topic,
            changed = false,
            refresh = false,
            message = "Database Editor help opened."
        });
    }

    private string CloseEditor(long requestId)
    {
        _discardRequested = true;
        BeginInvoke(Close);
        return Serialize(new
        {
            type = "actionResult",
            requestId,
            section = "close",
            changed = false,
            refresh = false,
            message = "Closing Database Package Editor."
        });
    }

    private async Task<string> ImportAssetAsync(string id, long requestId)
    {
        if (!await EnsureEditSessionAsync())
        {
            return Serialize(new { type = "actionResult", requestId, section = "assets", changed = false,
                message = "The editable database workspace could not be prepared." });
        }

        var existingIndex = int.TryParse(id, NumberStyles.None, CultureInfo.InvariantCulture, out var parsed)
            ? parsed
            : -1;
        var paths = AssetManager.CurrentSession.IndexedImagePaths;
        var existingPath = existingIndex >= 0 && existingIndex < paths.Count ? paths[existingIndex] : string.Empty;
        var category = string.IsNullOrWhiteSpace(existingPath) ? "Powers" : AssetCategory(existingPath);

        using var dialog = new OpenFileDialog
        {
            Title = $"Import {category} image",
            Filter = "PNG images (*.png)|*.png",
            CheckFileExists = true,
            Multiselect = false
        };
        if (dialog.ShowDialog(this) != DialogResult.OK)
        {
            return Serialize(new { type = "actionResult", requestId, section = "assets", changed = false,
                message = "Image import was cancelled." });
        }

        try
        {
            var fileName = await _editSession!.ImportImageAsync(dialog.FileName, category);
            return Serialize(new { type = "actionResult", requestId, section = "assets", changed = true,
                message = _editSession.SourceIsCustom
                    ? $"Imported '{fileName}' into {category}. Save & Close writes it to the custom package."
                    : $"Imported '{fileName}' into the {category} draft. Save & Close writes the selected provider database." });
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, ex.Message, "Image import failed", MessageBoxButtons.OK, MessageBoxIcon.Error);
            return Serialize(new { type = "actionResult", requestId, section = "assets", changed = false,
                message = ex.Message });
        }
    }

    private async Task<string> AddTranslationAsync(JsonElement request, long requestId)
    {
        if (!await EnsureEditSessionAsync())
        {
            return Serialize(new { type = "actionResult", requestId, section = "compatibility", changed = false,
                message = "The editable database workspace could not be prepared." });
        }

        try
        {
            if (!Enum.TryParse<LegacyRecordKind>(ReadString(request, "kind").Replace(" ", string.Empty), true, out var kind) ||
                kind == LegacyRecordKind.Unknown)
            {
                throw new InvalidDataException("Choose Power, Enhancement, or Enhancement Set as the translation record type.");
            }

            var legacyFullName = ReadString(request, "legacyFullName").Trim();
            if (legacyFullName.Length == 0)
                throw new InvalidDataException("The exact historical full identity is required.");

            int? staticIndex = null;
            var staticIndexText = ReadString(request, "staticIndex").Trim();
            if (staticIndexText.Length > 0)
            {
                if (!int.TryParse(staticIndexText, NumberStyles.None, CultureInfo.InvariantCulture, out var parsedIndex) || parsedIndex < 0)
                    throw new InvalidDataException("The optional legacy static index must be a non-negative whole number.");
                staticIndex = parsedIndex;
            }

            var intentionallyUnmapped = ReadString(request, "mode") == "2";
            var targetDataKey = ReadString(request, "targetDataKey").Trim();
            if (!intentionallyUnmapped)
            {
                targetDataKey = DataKey.Parse(targetDataKey).Value;
                var expectedKind = kind switch
                {
                    LegacyRecordKind.Power => RecordKind.Power,
                    LegacyRecordKind.Enhancement => RecordKind.Enhancement,
                    LegacyRecordKind.EnhancementSet => RecordKind.EnhancementSet,
                    _ => RecordKind.Unknown
                };
                var target = _editSession!.SourcePackage.Records.FirstOrDefault(record =>
                    record.Key.Equals(targetDataKey, StringComparison.OrdinalIgnoreCase));
                if (target is null)
                    throw new InvalidDataException($"The current canonical target '{targetDataKey}' does not exist in this database.");
                if (target.Kind != expectedKind)
                    throw new InvalidDataException($"The target '{targetDataKey}' is {target.Kind}, not {expectedKind}.");
            }
            else
            {
                targetDataKey = string.Empty;
            }

            var entry = new LegacyCompatibilityEntry
            {
                Kind = kind,
                StaticIndex = staticIndex,
                LegacyName = ReadString(request, "legacyName").Trim(),
                LegacyFullName = legacyFullName,
                Status = intentionallyUnmapped ? LegacyResolutionStatus.IntentionallyUnmapped : LegacyResolutionStatus.Resolved,
                TargetDataKey = targetDataKey,
                Reason = intentionallyUnmapped
                    ? "Reviewed in the Database Package Editor and intentionally left without a current target."
                    : "Reviewed database translation.",
                ResolutionMethod = _editSession!.SourcePackage.Manifest.Provider != ProviderId.Homecoming
                    ? LegacyResolutionMethod.ProviderBuildTranslation
                    : intentionallyUnmapped
                        ? LegacyResolutionMethod.PlannerIrrelevantOmission
                        : staticIndex.HasValue
                            ? LegacyResolutionMethod.ReviewedOverride
                            : LegacyResolutionMethod.ProviderBuildTranslation,
                Applicability = LegacyCompatibilityApplicability.BuildReferenceTranslation,
                ApplicabilityEvidence = "Database editor entry for serialized character-build compatibility.",
                Provenance = new PackageProvenance
                {
                    SourcePath = "local:database-package-editor",
                    SourceField = "legacy_compatibility",
                    SemanticReference = legacyFullName,
                    Reason = "Reviewed in the Database Package Editor."
                }
            };

            var entries = _editSession!.SourcePackage.LegacyCompatibility.Entries;
            if (entries.Any(existing => existing.Identity.Equals(entry.Identity, StringComparison.OrdinalIgnoreCase)))
                throw new InvalidDataException($"A translation for '{entry.Identity}' already exists.");
            entries.Add(entry);
            _editSession.SourcePackage.LegacyCompatibility.Canonicalize();
            _editSession.MarkPackageMetadataChanged();

            return Serialize(new { type = "actionResult", requestId, section = "compatibility", changed = true,
                message = $"Added reviewed {kind} translation for '{legacyFullName}'." });
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, ex.Message, "Translation was not added", MessageBoxButtons.OK, MessageBoxIcon.Error);
            return Serialize(new { type = "actionResult", requestId, section = "compatibility", changed = false,
                message = ex.Message });
        }
    }

    private async Task<string> DeleteTranslationAsync(string id, long requestId)
    {
        if (!await EnsureEditSessionAsync())
        {
            return Serialize(new { type = "actionResult", requestId, section = "compatibility", changed = false,
                message = "The editable database workspace could not be prepared." });
        }

        var parts = id.Split(':', 2);
        if (parts.Length != 2 || parts[0] != "legacy" ||
            !int.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out var index) ||
            index < 0 || index >= _editSession!.SourcePackage.LegacyCompatibility.Entries.Count)
        {
            return Serialize(new { type = "actionResult", requestId, section = "compatibility", changed = false,
                message = "Only reviewed legacy compatibility entries can be removed here." });
        }

        var entry = _editSession.SourcePackage.LegacyCompatibility.Entries[index];
        if (MessageBox.Show(this,
                $"Remove the reviewed {entry.Kind} translation for '{Display(entry.LegacyFullName, entry.LegacyName)}'?",
                "Remove build translation", MessageBoxButtons.YesNo, MessageBoxIcon.Warning) != DialogResult.Yes)
        {
            return Serialize(new { type = "actionResult", requestId, section = "compatibility", changed = false,
                message = "Translation removal was cancelled." });
        }

        _editSession.SourcePackage.LegacyCompatibility.Entries.RemoveAt(index);
        _editSession.MarkPackageMetadataChanged();
        return Serialize(new { type = "actionResult", requestId, section = "compatibility", changed = true,
            message = "Removed the reviewed build translation." });
    }

    private async Task<string> SaveDatabaseAsync(long requestId, bool saveAsNew)
    {
        var saved = await TrySaveDatabaseAsync(saveAsNew);
        return Serialize(new
        {
            type = "actionResult",
            requestId,
            section = "save",
            changed = saved,
            close = saved,
            message = saved ? "Database saved and validated." : "Database save was cancelled or did not complete."
        });
    }

    private async Task<bool> TrySaveDatabaseAsync(bool saveAsNew)
    {
        if (!await EnsureEditSessionAsync())
        {
            return false;
        }

        LocalDatabaseSaveRequest request;
        if (!saveAsNew)
        {
            request = new LocalDatabaseSaveRequest(
                LocalDatabaseSaveMode.EditCurrent,
                DatabaseSessionManager.Instance.Current.DisplayName,
                null,
                true);
        }
        else
        {
            using var wizard = new CustomDatabaseWizard(DatabaseSessionManager.Instance.Current);
            if (wizard.ShowDialog(this) != DialogResult.OK || wizard.Request is null)
            {
                return false;
            }

            request = new LocalDatabaseSaveRequest(
                LocalDatabaseSaveMode.CreateCustom,
                wizard.Request.DisplayName,
                wizard.Request,
                true);
        }

        try
        {
            UseWaitCursor = true;
            var result = await _editSession.SaveAsync(request, CancellationToken.None);
            _committed = true;
            MessageBox.Show(this,
                $"'{result.DisplayName}' was validated and written to:\r\n{result.PackagePath}",
                "Database saved", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return true;
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, ex.Message, "Database save failed", MessageBoxButtons.OK, MessageBoxIcon.Error);
            return false;
        }
        finally
        {
            UseWaitCursor = false;
        }
    }

    private async Task<string> RestorePreviousDatabaseAsync(long requestId)
    {
        if (!CanRestorePreviousDatabase())
        {
            return Serialize(new
            {
                type = "actionResult",
                requestId,
                section = "restore",
                changed = false,
                refresh = false,
                message = "No previous local database version is available."
            });
        }

        if (MessageBox.Show(this,
                "Restore the previous automatic backup of this database? The current package and unsaved editor changes will be replaced.",
                "Restore previous database", MessageBoxButtons.YesNo, MessageBoxIcon.Warning) != DialogResult.Yes)
        {
            return Serialize(new
            {
                type = "actionResult",
                requestId,
                section = "restore",
                changed = false,
                refresh = false,
                message = "Database restore was cancelled."
            });
        }

        if (!await EnsureEditSessionAsync())
        {
            return Serialize(new
            {
                type = "actionResult",
                requestId,
                section = "restore",
                changed = false,
                refresh = false,
                message = "The editable database workspace could not be prepared."
            });
        }

        try
        {
            UseWaitCursor = true;
            await _editSession!.RestorePreviousAsync(CancellationToken.None);
            _committed = true;
            MessageBox.Show(this, "The previous database was restored and activated.",
                "Database restored", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return Serialize(new
            {
                type = "actionResult",
                requestId,
                section = "restore",
                changed = true,
                close = true,
                message = "Previous database restored and activated."
            });
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, ex.Message, "Restore failed", MessageBoxButtons.OK, MessageBoxIcon.Error);
            return Serialize(new
            {
                type = "actionResult",
                requestId,
                section = "restore",
                changed = false,
                refresh = false,
                message = ex.Message
            });
        }
        finally
        {
            UseWaitCursor = false;
        }
    }

    internal string BuildSectionMessage(
        string section,
        string query,
        long requestId = 1,
        IReadOnlyCollection<string>? activeFilters = null,
        int offset = 0)
    {
        var database = DatabaseAPI.Database;
        var session = DatabaseSessionManager.Instance.Current;
        var duplicatePowersetNames = section == "powersets"
            ? database.Powersets.Where(item => item is not null)
                .GroupBy(item => $"{item!.GroupName}\u001f{item.DisplayName}", StringComparer.OrdinalIgnoreCase)
                .Where(group => group.Skip(1).Any())
                .Select(group => group.Key)
                .ToHashSet(StringComparer.OrdinalIgnoreCase)
            : new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var source = section switch
        {
            "overview" => OverviewItems(),
            "power-groups" => database.Powersets
                .Where(item => item is not null && !string.IsNullOrWhiteSpace(item.GroupName))
                .GroupBy(item => item!.GroupName, StringComparer.OrdinalIgnoreCase)
                .Select(group => BrowserItem(group.Key, group.Key, $"{group.Count():N0} powersets", "Power groups")),
            "archetypes" => (database.Classes ?? []).Select((item, index) =>
                BrowserItem(index, item.DisplayName, item.Playable ? "Playable" : item.Pet ? "Pet" : "Internal",
                    item.Playable ? "Playable archetypes" : item.Pet ? "Pet archetypes" : "Internal archetypes",
                    item.ClassType.ToString(),
                    [item.Playable ? "kind=Playable" : item.Pet ? "kind=Pet" : "kind=Internal", $"class={item.ClassName}"], item.Column)),
            "powersets" => database.Powersets.Select((item, index) =>
                item is null
                    ? BrowserItem(index, "(missing powerset)", "Missing", "Missing records", tags: ["type=Missing"])
                    : BrowserItem(index, PowersetBrowserName(item, duplicatePowersetNames),
                        $"{item.FullName} · {item.SetType} · {item.Powers.Length:N0} powers",
                        Display(item.GroupName, item.SetType.ToString()), item.SetType.ToString(),
                        PowersetTags(item, database.Classes ?? []))),
            "powers" => database.Power.Select((item, index) =>
                item is null
                    ? BrowserItem(index, "(missing power)", "Missing", "Missing records", tags: ["picker=Missing"])
                    : BrowserItem(index, item.DisplayName,
                        $"{item.GroupName}.{item.SetName} · level {Math.Max(0, item.Available)}{(item.HiddenPower ? " · hidden in build picker" : string.Empty)}",
                        Display(item.GroupName, "Ungrouped powers"), Display(item.SetName, "Unassigned powerset"),
                        [$"picker={(item.HiddenPower ? "Hidden" : "Visible")}", $"type={item.PowerType}",
                            $"group={item.GroupName}", $"powerset={item.GroupName}.{item.SetName}"],
                        Math.Max(0, item.Available))),
            "entities" => database.Entities.Select((item, index) =>
                BrowserItem(index, Display(item.DisplayName, item.UID), item.EntityType.ToString(),
                    item.EntityType.ToString(), item.IsRealPet ? "Real pets" : item.IsPseudoPet ? "Pseudo-pets" : "Other entities",
                    [$"kind={(item.IsRealPet ? "Real Pet" : item.IsPseudoPet ? "Pseudo-pet" : "Other")}"])),
            "enhancements" => database.Enhancements.Select((item, index) =>
                item is null
                    ? BrowserItem(index, "(missing enhancement)", "Missing", "Missing records", tags: ["kind=Missing"])
                    : EnhancementBrowserItem(item, index)),
            "sets" => database.EnhancementSets.Select((item, index) =>
                EnhancementSetBrowserItem(item, index)),
            "recipes" => database.Recipes.Select((item, index) =>
                BrowserItem(index, Display(item.ExternalName, item.InternalName),
                    $"{item.Rarity} · {item.Item.Length:N0} level entries", item.Rarity.ToString(),
                    RecipeFamily(item), [$"rarity={item.Rarity}"])),
            "salvage" => database.Salvage.Select((item, index) =>
                BrowserItem(index, Display(item.ExternalName, item.InternalName),
                    $"{item.Rarity} {item.Origin} · levels {item.LevelMin + 1}–{item.LevelMax + 1}",
                    item.Origin.ToString(), item.Rarity.ToString(),
                    [$"origin={item.Origin}", $"rarity={item.Rarity}"])),
            "class-attributes" => database.ClassAttributes.OrderBy(item => item.Key, StringComparer.OrdinalIgnoreCase)
                .Select(item => BrowserItem(item.Key, Display(item.Value.DisplayName, item.Key),
                    item.Value.Playable ? "Playable" : "Non-playable", "Class attributes",
                    item.Value.PrimaryCategory, [item.Value.Playable ? "kind=Playable" : "kind=Internal"])),
            "gcm" => database.EffectIds.Select((item, index) =>
                BrowserItem(index, item, "Global chance modifier", "Global chance modifiers")),
            "rules" => RuleItems(),
            "assets" => AssetManager.CurrentSession.IndexedImagePaths.Select(AssetBrowserItem),
            "compatibility" => CompatibilityItems(session),
            "compatibility-epochs" => HistoricalEpochItems(session),
            _ => Array.Empty<(string Id, string Name, string Meta, string Group, string Subgroup, string[] Tags, int Order)>()
        };

        return BuildListResponse(section, query, requestId, source, activeFilters ?? [], offset);
    }

    internal string BuildRecordMessage(string section, string id, long requestId = 1)
    {
        try
        {
            var response = section switch
            {
                "overview" => BuildOverviewRecord(id, requestId),
                "archetypes" => BuildArchetypeRecord(ParseIndex(id), requestId),
                "powersets" => BuildPowersetRecord(ParseIndex(id), requestId),
                "powers" => BuildPowerRecord(ParseIndex(id), requestId),
                "entities" => BuildEntityRecord(ParseIndex(id), requestId),
                "enhancements" => BuildEnhancementRecord(ParseIndex(id), requestId),
                "sets" => BuildEnhancementSetRecord(ParseIndex(id), requestId),
                "recipes" => BuildRecipeRecord(ParseIndex(id), requestId),
                "salvage" => BuildSalvageRecord(ParseIndex(id), requestId),
                "class-attributes" => BuildClassAttributeRecord(id, requestId),
                "gcm" => BuildGlobalChanceModifierRecord(ParseIndex(id), requestId),
                "rules" => BuildRuleRecord(id, requestId),
                "assets" => BuildAssetRecord(ParseIndex(id), requestId),
                "compatibility" => BuildCompatibilityRecord(id, requestId),
                "compatibility-epochs" => BuildHistoricalEpochRecord(ParseIndex(id), requestId),
                _ => throw new InvalidDataException($"Unknown database editor area '{section}'.")
            };
            return Serialize(response);
        }
        catch (Exception ex)
        {
            return Serialize(new { type = "bridgeError", requestId, message = ex.Message });
        }
    }

    internal string BuildValidationMessage(long requestId = 1)
    {
        var diagnostics = DatabaseSessionManager.Instance.Current.RuntimeDiagnostics;
        return Serialize(new
        {
            type = "validationResult",
            requestId,
            errors = diagnostics.Count(item => item.Severity == DiagnosticSeverity.Error),
            warnings = diagnostics.Count(item => item.Severity == DiagnosticSeverity.Warning),
            message = diagnostics.Count == 0
                ? "The active runtime database has no validation diagnostics."
                : $"{diagnostics.Count:N0} runtime diagnostics are available in Overview / Validation."
        });
    }

    private string BuildListResponse(
        string section,
        string query,
        long requestId,
        IEnumerable<(string Id, string Name, string Meta, string Group, string Subgroup, string[] Tags, int Order)> source,
        IReadOnlyCollection<string> activeFilters,
        int offset)
    {
        var allItems = source.ToArray();
        var normalized = query.Trim();
        var normalizedFilters = activeFilters
            .Select(value => value.Trim())
            .Where(value => value.Contains('=') && value.Length > 2)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();
        var matches = allItems
            .Where(item => normalized.Length == 0 ||
                           item.Name.Contains(normalized, StringComparison.OrdinalIgnoreCase) ||
                           item.Meta.Contains(normalized, StringComparison.OrdinalIgnoreCase) ||
                           item.Group.Contains(normalized, StringComparison.OrdinalIgnoreCase) ||
                           item.Subgroup.Contains(normalized, StringComparison.OrdinalIgnoreCase) ||
                           item.Id.Contains(normalized, StringComparison.OrdinalIgnoreCase) ||
                           ((section is "archetypes" or "powersets" or "powers") &&
                            SectionKey(section, item.Id).Contains(normalized, StringComparison.OrdinalIgnoreCase)))
            .Where(item => normalizedFilters.All(filter => item.Tags.Contains(filter, StringComparer.OrdinalIgnoreCase)))
            .OrderBy(item => item.Group, StringComparer.OrdinalIgnoreCase)
            .ThenBy(item => item.Subgroup, StringComparer.OrdinalIgnoreCase)
            .ThenBy(item => item.Order)
            .ThenBy(item => item.Name, StringComparer.OrdinalIgnoreCase)
            .ThenBy(item => item.Id, StringComparer.OrdinalIgnoreCase)
            .ToArray();
        var pageOffset = matches.Length == 0 ? 0 : Math.Min(Math.Max(0, offset) / BrowserResultLimit, (matches.Length - 1) / BrowserResultLimit) * BrowserResultLimit;
        var items = matches.Skip(pageOffset).Take(BrowserResultLimit)
            .Select(item => new
            {
                id = item.Id,
                key = SectionKey(section, item.Id),
                name = item.Name,
                meta = item.Meta,
                group = item.Group,
                subgroup = item.Subgroup,
                tags = item.Tags,
                icon = RuntimeImageUrl(section, item.Id),
                cells = SectionCells(section, item.Id, item.Name, item.Meta)
            })
            .ToArray();
        return Serialize(new
        {
            type = "sectionData",
            requestId,
            section,
            count = matches.Length,
            shown = items.Length,
            offset = pageOffset,
            pageSize = BrowserResultLimit,
            limited = pageOffset + items.Length < matches.Length,
            filters = BuildFilterDefinitions(allItems, normalizedFilters),
            columns = SectionColumns(section),
            items
        });
    }

    private static string[] SectionColumns(string section) => section switch
    {
        "power-groups" => ["Group", "Powersets"],
        "archetypes" => ["Archetype", "Class", "Playable", "Primary Group", "Secondary Group"],
        "powersets" => ["Set", "Name", "Type", "Powers"],
        "powers" => ["Power", "Name", "Level"],
        "entities" => ["Entity", "Name", "Type"],
        "enhancements" => ["Name", "Variant", "Type", "Levels", "Set"],
        "sets" => ["Set Name", "Variants", "Type", "Min Level", "Max Level", "Enhancements", "Effects", "PvP Effects"],
        "recipes" => ["Recipe", "Enhancement", "Rarity", "Entries", "Flags"],
        "salvage" => ["Name", "Origin", "Rarity", "Level"],
        "class-attributes" => ["Class", "Display Name", "Playable", "Named Tables"],
        "gcm" => ["Modifier"],
        "assets" => ["Image", "Category", "Source", "Dimensions"],
        "compatibility" => ["Type", "Legacy Reference", "Current Target", "Status", "Resolution", "Ownership"],
        "compatibility-epochs" => ["Epoch", "Sort Version", "Build Tags", "Powers", "Enhancements", "Earlier Versions"],
        _ => ["Name", "Details"]
    };

    private string[] SectionCells(string section, string id, string name, string meta)
    {
        var database = DatabaseAPI.Database;
        return section switch
        {
            "power-groups" => [name, database.Powersets.Count(item => item is not null && item.GroupName.Equals(id, StringComparison.OrdinalIgnoreCase)).ToString("N0")],
            "archetypes" => ArchetypeCells(ItemAt(database.Classes ?? [], ParseIndex(id), "archetype")),
            "powersets" => PowersetCells(ItemAt(database.Powersets, ParseIndex(id), "powerset")),
            "powers" => PowerCells(ItemAt(database.Power, ParseIndex(id), "power")),
            "entities" => EntityCells(ItemAt(database.Entities, ParseIndex(id), "entity")),
            "enhancements" => EnhancementCells(ItemAt(database.Enhancements, ParseIndex(id), "enhancement"), ParseIndex(id)),
            "sets" => SetCells(ItemAt(database.EnhancementSets, ParseIndex(id), "enhancement set"), ParseIndex(id)),
            "recipes" => RecipeCells(ItemAt(database.Recipes, ParseIndex(id), "recipe")),
            "salvage" => SalvageCells(ItemAt(database.Salvage, ParseIndex(id), "salvage")),
            "class-attributes" => ClassAttributeCells(database.ClassAttributes[id]),
            "gcm" => [name],
            "assets" => AssetCells(ParseIndex(id)),
            "compatibility" => CompatibilityCells(DatabaseSessionManager.Instance.Current, id),
            "compatibility-epochs" => HistoricalEpochCells(DatabaseSessionManager.Instance.Current, ParseIndex(id)),
            _ => [name, meta]
        };
    }

    private static string SectionKey(string section, string id)
    {
        var database = DatabaseAPI.Database;
        return section switch
        {
            "power-groups" or "class-attributes" => id,
            "archetypes" => ItemAt(database.Classes ?? [], ParseIndex(id), "archetype").ClassName,
            "powersets" => ItemAt(database.Powersets, ParseIndex(id), "powerset").FullName,
            "powers" => ItemAt(database.Power, ParseIndex(id), "power").FullName,
            _ => id
        };
    }

    private static string? RuntimeImageUrl(string section, string id)
    {
        if (section.Equals("power-groups", StringComparison.OrdinalIgnoreCase))
        {
            var archetypeIndex = ResolvePowerGroupArchetypeIndex(id);
            return archetypeIndex >= 0
                ? RuntimeImageUrl("archetypes", archetypeIndex.ToString(CultureInfo.InvariantCulture))
                : null;
        }

        if (!RuntimeImageSections.Contains(section) ||
            !int.TryParse(id, NumberStyles.None, CultureInfo.InvariantCulture, out var index) ||
            index < 0)
        {
            return null;
        }

        var sessionToken = AssetManager.CurrentSession.GetHashCode().ToString("X8", CultureInfo.InvariantCulture);
        return $"{RuntimeImageOrigin.Scheme}://{RuntimeImageOrigin.Host}/runtime-image/{section}/{index}.png?session={sessionToken}";
    }

    internal static int ResolvePowerGroupArchetypeIndex(string groupName)
    {
        if (string.IsNullOrWhiteSpace(groupName))
        {
            return -1;
        }

        var candidates = (DatabaseAPI.Database.Classes ?? [])
            .Select((archetype, index) => (Archetype: archetype, Index: index))
            .Where(candidate => candidate.Archetype is not null &&
                                (candidate.Archetype.PrimaryGroup.Equals(groupName, StringComparison.OrdinalIgnoreCase) ||
                                 candidate.Archetype.SecondaryGroup.Equals(groupName, StringComparison.OrdinalIgnoreCase)))
            .OrderByDescending(candidate => candidate.Archetype.Playable)
            .ThenBy(candidate => candidate.Index);
        foreach (var candidate in candidates)
        {
            if (AssetManager.ResolveArchetypeImagePath(candidate.Archetype.ClassName) is not null)
            {
                return candidate.Index;
            }
        }

        return -1;
    }

    private static string[] AssetCells(int index)
    {
        var path = ItemAt(AssetManager.CurrentSession.IndexedImagePaths, index, "image asset");
        return [Path.GetFileName(path), AssetCategory(path), AssetSource(path), ImageDimensions(path)];
    }

    private static (string Id, string Name, string Meta, string Group, string Subgroup, string[] Tags, int Order)
        AssetBrowserItem(string path, int index)
    {
        var category = AssetCategory(path);
        var source = AssetSource(path);
        return BrowserItem(index, Path.GetFileName(path), ImageDimensions(path), category, source,
            [$"category={category}", $"source={source}"]);
    }

    private static string AssetCategory(string path)
    {
        var directory = Path.GetFileName(Path.GetDirectoryName(path));
        return string.IsNullOrWhiteSpace(directory) ? "Other" : directory;
    }

    private static string AssetSource(string path)
    {
        var providerRoot = AssetManager.CurrentSession.ProviderRoot;
        return !string.IsNullOrWhiteSpace(providerRoot) &&
               path.StartsWith(providerRoot, StringComparison.OrdinalIgnoreCase)
            ? "Active database"
            : "Shared Mids";
    }

    private static string ImageDimensions(string path)
    {
        try
        {
            // Reading the fixed PNG signature/IHDR header avoids decoding every image while
            // the asset catalog is being listed. Full decoding remains lazy and budgeted by
            // AssetManager when an image is actually requested by the editor.
            Span<byte> header = stackalloc byte[24];
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            if (stream.Read(header) != header.Length ||
                !header[..8].SequenceEqual(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 }) ||
                !header[12..16].SequenceEqual("IHDR"u8))
            {
                return "Unreadable PNG";
            }

            var width = BinaryPrimitives.ReadInt32BigEndian(header[16..20]);
            var height = BinaryPrimitives.ReadInt32BigEndian(header[20..24]);
            return width > 0 && height > 0 ? $"{width} × {height} PNG" : "Unreadable PNG";
        }
        catch
        {
            return "Unreadable PNG";
        }
    }

    private static string[] ArchetypeCells(Archetype item) =>
        [item.DisplayName, item.ClassName, YesNo(item.Playable), item.PrimaryGroup, item.SecondaryGroup];

    private static string[] PowersetCells(IPowerset item) =>
        [item.SetName, item.DisplayName, item.SetType.ToString(), item.Powers.Length.ToString("N0")];

    private static string PowersetBrowserName(IPowerset powerset, IReadOnlySet<string> duplicateNames)
    {
        return duplicateNames.Contains($"{powerset.GroupName}\u001f{powerset.DisplayName}")
            ? $"{powerset.DisplayName} ({powerset.SetName})"
            : powerset.DisplayName;
    }

    private static string[] PowerCells(IPower item) =>
        [item.PowerName, item.DisplayName, Math.Max(0, item.Available).ToString(CultureInfo.InvariantCulture)];

    private static string[] EntityCells(SummonedEntity item) =>
        [item.UID, item.DisplayName, item.EntityType.ToString()];

    private static string[] EnhancementCells(IEnhancement item, int index)
    {
        var type = item.IsProc ? "Proc" : item.TypeID.ToString();
        var variant = EnhancementVariant(item, index);
        return [item.Name, variant.HasValue ? SetVariantDisplayName(variant.Value) : "—", type,
            EnhancementLevelRange(item), item.UIDSet];
    }

    private static string EnhancementLevelRange(IEnhancement enhancement)
    {
        var minimum = enhancement.LevelMin + 1;
        var maximum = enhancement.LevelMax + 1;
        return minimum == maximum
            ? minimum.ToString(CultureInfo.InvariantCulture)
            : $"{minimum}–{maximum}";
    }

    private static string[] SetCells(EnhancementSet item, int index)
    {
        var variants = DatabaseAPI.GetAvailableSetVariants(index)
            .OrderBy(DatabaseAPI.GetSetVariantSortKey)
            .ToArray();
        return [Display(item.DisplayName, item.Uid), Display(SetVariantSummary(variants), "—"), SetTypeName(item.SetType),
            item.LevelMin.ToString(CultureInfo.InvariantCulture), item.LevelMax.ToString(CultureInfo.InvariantCulture),
            DatabaseAPI.GetVisibleSetPieceCount(index).ToString("N0"), item.Bonus.Length.ToString("N0"),
            item.SpecialBonus.Length.ToString("N0")];
    }

    private static (string Id, string Name, string Meta, string Group, string Subgroup, string[] Tags, int Order)
        EnhancementBrowserItem(IEnhancement enhancement, int index)
    {
        var variant = EnhancementVariant(enhancement, index);
        var variantLabel = variant.HasValue ? SetVariantDisplayName(variant.Value) : string.Empty;
        var family = EnhancementFamilyName(enhancement);
        var pieceOrder = index;
        if (DatabaseAPI.TryGetSetPieceIndexForEnhancement(index, out var setId, out var pieceIndex))
        {
            family = Display(DatabaseAPI.Database.EnhancementSets[setId].DisplayName, family);
            pieceOrder = pieceIndex;
        }

        var tags = new List<string>
        {
            $"kind={(enhancement.IsProc ? "Proc" : "Enhancement")}",
            $"type={enhancement.TypeID}"
        };
        if (variantLabel.Length > 0)
        {
            tags.Add($"variant={variantLabel}");
        }

        var meta = enhancement.IsProc ? "Proc" : enhancement.TypeID.ToString();
        if (variantLabel.Length > 0)
        {
            meta += $" · {variantLabel}";
        }

        return BrowserItem(index, enhancement.Name, meta, family,
            variant.HasValue ? $"{DatabaseAPI.GetSetVariantSortKey(variant.Value):D2} {variantLabel}" : enhancement.Name,
            tags.ToArray(), pieceOrder);
    }

    private static (string Id, string Name, string Meta, string Group, string Subgroup, string[] Tags, int Order)
        EnhancementSetBrowserItem(EnhancementSet enhancementSet, int index)
    {
        var projection = DatabaseAPI.GetEnhancementSetProjection(index);
        var variants = projection.AvailableVariants
            .OrderBy(DatabaseAPI.GetSetVariantSortKey)
            .ToArray();
        var tags = new List<string> { $"category={SetTypeName(enhancementSet.SetType)}" };
        tags.AddRange(variants.Select(variant => $"variant={SetVariantDisplayName(variant)}"));

        return BrowserItem(index, Display(enhancementSet.DisplayName, enhancementSet.Uid),
            $"{projection.VisiblePieces.Count:N0} pieces · {variants.Length:N0} variants",
            SetTypeName(enhancementSet.SetType), Display(enhancementSet.DisplayName, enhancementSet.Uid),
            tags.ToArray(), variants.Length == 0 ? int.MaxValue : DatabaseAPI.GetSetVariantSortKey(variants[0]));
    }

    private static SetVariantKind? EnhancementVariant(IEnhancement enhancement, int index)
    {
        return enhancement.TypeID is Enums.eType.InventO or Enums.eType.SetO
            ? DatabaseAPI.GetSetVariantKind(index)
            : null;
    }

    private static string SetVariantSummary(IEnumerable<SetVariantKind> variants) =>
        string.Join(" / ", variants.Select(SetVariantDisplayName));

    private static string SetVariantDisplayName(SetVariantKind variant) => variant switch
    {
        SetVariantKind.Attuned => "Attuned",
        SetVariantKind.Superior => "Superior",
        SetVariantKind.SuperiorAttuned => "Superior Attuned",
        _ => "Crafted"
    };

    private static string EnhancementFamilyName(IEnhancement enhancement)
    {
        if (enhancement.nIDSet >= 0 && enhancement.nIDSet < DatabaseAPI.Database.EnhancementSets.Count)
        {
            var enhancementSet = DatabaseAPI.Database.EnhancementSets[enhancement.nIDSet];
            return Display(enhancementSet.DisplayName, enhancementSet.Uid);
        }

        return Display(enhancement.UIDSet, enhancement.TypeID.ToString());
    }

    private static string[] RecipeCells(Recipe item)
    {
        var database = DatabaseAPI.Database;
        var enhancement = item.EnhIdx >= 0 && item.EnhIdx < database.Enhancements.Length
            ? database.Enhancements[item.EnhIdx].Name
            : Display(item.Enhancement, "None");
        var flags = string.Join(", ", new[]
        {
            item.IsGeneric ? "Generic" : string.Empty,
            item.IsVirtual ? "Virtual" : string.Empty,
            item.IsHidden ? "Hidden" : string.Empty
        }.Where(value => value.Length > 0));
        return [Display(item.ExternalName, item.InternalName), enhancement, item.Rarity.ToString(),
            item.Item.Length.ToString("N0"), flags.Length == 0 ? "—" : flags];
    }

    private static string[] SalvageCells(Salvage item) =>
        [Display(item.ExternalName, item.InternalName), item.Origin.ToString(), item.Rarity.ToString(), $"{item.LevelMin + 1}–{item.LevelMax + 1}"];

    private static string[] ClassAttributeCells(OmniClassAttributeTable item) =>
        [item.ClassName, item.DisplayName, YesNo(item.Playable), item.NamedTables.Count.ToString("N0")];

    private static bool IsReviewedResolution(LegacyResolutionMethod method) => method is
        LegacyResolutionMethod.ReviewedOverride or
        LegacyResolutionMethod.ReviewedProviderAlias or
        LegacyResolutionMethod.ProviderBuildTranslation;

    private static string CompatibilityOwnership(LegacyResolutionMethod method) =>
        IsReviewedResolution(method) ? "Reviewed" : "Generated";

    private static string CompatibilityKindDisplay(LegacyRecordKind kind) => kind switch
    {
        LegacyRecordKind.EnhancementSet => "Enhancement set",
        LegacyRecordKind.Enhancement => "Enhancement",
        LegacyRecordKind.Power => "Power",
        _ => "Unknown"
    };

    private static string CompatibilityStatusDisplay(LegacyResolutionStatus status) => status switch
    {
        LegacyResolutionStatus.IntentionallyUnmapped => "Intentionally unmapped",
        LegacyResolutionStatus.NotApplicable => "Not applicable",
        LegacyResolutionStatus.Resolved => "Resolved",
        _ => "Unresolved"
    };

    private static string CompatibilityApplicabilityDisplay(LegacyCompatibilityApplicability applicability) => applicability switch
    {
        LegacyCompatibilityApplicability.BuildSerialized => "Serialized build identity",
        LegacyCompatibilityApplicability.PlannerSynthetic => "Planner-only synthetic identity",
        LegacyCompatibilityApplicability.DependencyOnlyNotSerialized => "Dependency only · not serialized",
        LegacyCompatibilityApplicability.BuildReferenceTranslation => "Build reference translation",
        _ => "Unknown"
    };

    private static string CompatibilityMethodDisplay(LegacyResolutionMethod method) => method switch
    {
        LegacyResolutionMethod.ReviewedOverride => "Reviewed override",
        LegacyResolutionMethod.ExactStableKey => "Exact stable key",
        LegacyResolutionMethod.ExactLegacyFullName => "Exact legacy full identity",
        LegacyResolutionMethod.ReviewedProviderAlias => "Reviewed provider alias",
        LegacyResolutionMethod.ExactCanonicalIdentity => "Exact canonical identity",
        LegacyResolutionMethod.PlannerIrrelevantOmission => "Planner-irrelevant omission",
        LegacyResolutionMethod.ProviderBuildTranslation => "Provider build translation",
        LegacyResolutionMethod.ExactSourceIdentityOutsidePlannerScope => "Exact source identity outside planner scope",
        LegacyResolutionMethod.HistoricalEpochLookup => "Historical epoch lookup",
        _ => "No resolution method"
    };

    private static string CompatibilityTargetDisplay(string targetDataKey)
    {
        if (string.IsNullOrWhiteSpace(targetDataKey)) return "No current target";
        if (!DataKey.TryParse(targetDataKey, out var targetKey)) return targetDataKey;
        var words = targetKey.Identity.Replace('.', ' ').Replace('_', ' ').Replace('-', ' ');
        return CultureInfo.InvariantCulture.TextInfo.ToTitleCase(words.ToLowerInvariant());
    }

    private string[] CompatibilityCells(DatabaseSession session, string id)
    {
        var aliases = _editSession?.SourcePackage.Aliases ?? session.Aliases;
        var entries = _editSession?.SourcePackage.LegacyCompatibility.Entries ?? session.LegacyCompatibility.Entries;
        var parts = id.Split(':', 2);
        if (parts.Length != 2 || !int.TryParse(parts[1], out var index))
            return ["Invalid", id, "—", "—", "—", "—"];
        if (parts[0] == "alias")
        {
            var alias = ItemAt(aliases, index, "provider alias");
            return ["Provider alias", alias.SourceKey, CompatibilityTargetDisplay(alias.TargetKey), "Resolved", "Reviewed provider alias", "Reviewed"];
        }

        var entry = ItemAt(entries, index, "legacy compatibility entry");
        var reference = entry.StaticIndex is { } staticIndex
            ? $"#{staticIndex} · {Display(entry.LegacyFullName, entry.LegacyName)}"
            : Display(entry.LegacyFullName, entry.LegacyName);
        return [CompatibilityKindDisplay(entry.Kind), reference, CompatibilityTargetDisplay(entry.TargetDataKey),
            CompatibilityStatusDisplay(entry.Status), CompatibilityMethodDisplay(entry.ResolutionMethod),
            CompatibilityOwnership(entry.ResolutionMethod)];
    }

    private static string[] HistoricalEpochCells(DatabaseSession session, int index)
    {
        var epoch = ItemAt(session.LegacyCompatibility.GetHistoricalEpochs(), index, "historical database epoch");
        return [epoch.EpochId, epoch.SortVersion, string.Join(", ", epoch.BuildVersions),
            epoch.Powers.Count.ToString("N0"), epoch.Enhancements.Count.ToString("N0"), YesNo(epoch.CoversEarlierVersions)];
    }

    private static string[] PowersetTags(IPowerset powerset, IEnumerable<Archetype> archetypes)
    {
        var classTags = archetypes
            .Where(archetype =>
                string.Equals(archetype.PrimaryGroup, powerset.GroupName, StringComparison.OrdinalIgnoreCase) ||
                string.Equals(archetype.SecondaryGroup, powerset.GroupName, StringComparison.OrdinalIgnoreCase) ||
                string.Equals(archetype.ClassName, powerset.ATClass, StringComparison.OrdinalIgnoreCase))
            .Select(archetype => $"class={archetype.ClassName}");
        return classTags
            .Prepend($"group={powerset.GroupName}")
            .Prepend($"type={powerset.SetType}")
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();
    }

    private static IEnumerable<(string Id, string Name, string Meta, string Group, string Subgroup, string[] Tags, int Order)> OverviewItems() =>
    [
        BrowserItem("identity", "Identity & lineage", "Package", "Package"),
        BrowserItem("revision", "Revision & provenance", "Package", "Package", order: 1),
        BrowserItem("coverage", "Runtime record coverage", "Database", "Runtime", order: 2),
        BrowserItem("validation", "Validation diagnostics", "Runtime", "Runtime", order: 3)
    ];

    private static IEnumerable<(string Id, string Name, string Meta, string Group, string Subgroup, string[] Tags, int Order)> RuleItems() =>
    [
        BrowserItem("combat", "Combat modifiers", "Player PvE/PvP", "Combat rules"),
        BrowserItem("planner", "Static planner profile", "Encounter assumptions", "Combat rules", order: 1),
        BrowserItem("class-attributes", "Class attributes", "Archetype limits", "Character rules"),
        BrowserItem("progression", "Level & slot progression", "Levels 1–50", "Character rules", order: 1),
        BrowserItem("origins", "Origins", "Enhancement lineage", "Item rules"),
        BrowserItem("server", "Base planner values", "Server data", "Provider values")
    ];

    private IEnumerable<(string Id, string Name, string Meta, string Group, string Subgroup, string[] Tags, int Order)> CompatibilityItems(DatabaseSession session)
    {
        var legacySource = _editSession?.SourcePackage.LegacyCompatibility.Entries ?? session.LegacyCompatibility.Entries;
        var aliasSource = _editSession?.SourcePackage.Aliases ?? session.Aliases;
        var legacy = legacySource.Select((entry, index) =>
        {
            var ownership = CompatibilityOwnership(entry.ResolutionMethod);
            var view = entry.Status == LegacyResolutionStatus.Unresolved
                ? "Needs attention"
                : ownership == "Reviewed"
                    ? "Reviewed translations"
                    : "Generated compatibility";
            return BrowserItem($"legacy:{index}", Display(entry.LegacyFullName, entry.LegacyName),
                $"{CompatibilityKindDisplay(entry.Kind)} · {CompatibilityStatusDisplay(entry.Status)}",
                "Build translations", CompatibilityKindDisplay(entry.Kind),
                [$"view={view}", $"record-type={CompatibilityKindDisplay(entry.Kind)}",
                    $"applicability={CompatibilityApplicabilityDisplay(entry.Applicability)}"]);
        });
        var aliases = aliasSource.Select((entry, index) =>
            BrowserItem($"alias:{index}", entry.SourceKey, $"Alias · {entry.TargetProvider}",
                "Provider aliases", entry.SourceProvider.ToString(),
                ["view=Provider aliases", "record-type=Provider alias", "applicability=Build reference translation"]));
        return legacy.Concat(aliases);
    }

    private static IEnumerable<(string Id, string Name, string Meta, string Group, string Subgroup, string[] Tags, int Order)> HistoricalEpochItems(DatabaseSession session) =>
        session.LegacyCompatibility.GetHistoricalEpochs().Select((epoch, index) =>
            BrowserItem(index, epoch.EpochId, $"{epoch.BuildVersions.Count:N0} build tags · {epoch.Powers.Count:N0} powers · {epoch.Enhancements.Count:N0} enhancements",
                "Historical database epochs", epoch.SortVersion,
                [epoch.CoversEarlierVersions ? "coverage=Earlier versions" : "coverage=Exact build tags"]));

    private static (string Id, string Name, string Meta, string Group, string Subgroup, string[] Tags, int Order) BrowserItem(
        int id,
        string name,
        string meta,
        string group,
        string subgroup = "",
        string[]? tags = null,
        int order = 0) => BrowserItem(id.ToString(CultureInfo.InvariantCulture), name, meta, group, subgroup, tags, order);

    private static (string Id, string Name, string Meta, string Group, string Subgroup, string[] Tags, int Order) BrowserItem(
        string id,
        string name,
        string meta,
        string group,
        string subgroup = "",
        string[]? tags = null,
        int order = 0) => (id, name, meta, group, subgroup, tags ?? [], order);

    private static object[] BuildFilterDefinitions(
        IEnumerable<(string Id, string Name, string Meta, string Group, string Subgroup, string[] Tags, int Order)> source,
        IReadOnlyCollection<string> activeFilters) => source
        .SelectMany(item => item.Tags)
        .Select(tag => tag.Split('=', 2))
        .Where(parts => parts.Length == 2 && parts[0].Length > 0 && parts[1].Length > 0)
        .Where(parts => !IsInternalFilterKey(parts[0]))
        .GroupBy(parts => parts[0], StringComparer.OrdinalIgnoreCase)
        .OrderBy(group => FilterOrder(group.Key))
        .ThenBy(group => group.Key, StringComparer.OrdinalIgnoreCase)
        .Select(group => (object)new
        {
            key = group.Key,
            label = FilterLabel(group.Key),
            selected = activeFilters.FirstOrDefault(filter => filter.StartsWith($"{group.Key}=", StringComparison.OrdinalIgnoreCase)) ?? string.Empty,
            options = group.Select(parts => parts[1])
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .OrderBy(value => FilterOptionOrder(group.Key, value))
                .ThenBy(value => value, StringComparer.OrdinalIgnoreCase)
                .Select(value => new { value = $"{group.Key}={value}", label = value })
                .ToArray()
        })
        .ToArray();

    private static bool IsInternalFilterKey(string key) =>
        key.Equals("group", StringComparison.OrdinalIgnoreCase) ||
        key.Equals("class", StringComparison.OrdinalIgnoreCase) ||
        key.Equals("powerset", StringComparison.OrdinalIgnoreCase);

    private static int FilterOrder(string key) => key.ToLowerInvariant() switch
    {
        "view" => 0,
        "record-type" => 1,
        "applicability" => 2,
        "kind" => 0,
        "picker" => 1,
        "type" => 2,
        "variant" => 3,
        "category" => 4,
        "origin" => 5,
        "rarity" => 6,
        "status" => 7,
        _ => 20
    };

    private static string FilterLabel(string key) => key.ToLowerInvariant() switch
    {
        "view" => "View",
        "record-type" => "Record Type",
        "applicability" => "Planner Use",
        "kind" => "Show",
        "picker" => "Build Picker",
        "type" => "Type",
        "variant" => "Variant",
        "category" => "Category",
        "origin" => "Origin",
        "rarity" => "Rarity",
        "status" => "Status",
        _ => CultureInfo.InvariantCulture.TextInfo.ToTitleCase(key.Replace('-', ' '))
    };

    private static int FilterOptionOrder(string key, string value)
    {
        if (!key.Equals("view", StringComparison.OrdinalIgnoreCase)) return 0;
        return value switch
        {
            "Needs attention" => 0,
            "Reviewed translations" => 1,
            "Provider aliases" => 2,
            "Generated compatibility" => 3,
            _ => 10
        };
    }

    private static string RecipeFamily(Recipe recipe)
    {
        var value = Display(recipe.ExternalName, recipe.InternalName);
        var separator = value.IndexOf(':');
        return separator > 0 ? value[..separator].Trim() : recipe.IsGeneric ? "Generic recipes" : "Named recipes";
    }

    private static string PackagePathGroup(string entryPath)
    {
        var normalized = entryPath.Replace('\\', '/').Trim('/');
        var separator = normalized.IndexOf('/');
        return separator > 0 ? normalized[..separator] : "Root";
    }

    private static object BuildOverviewRecord(string id, long requestId)
    {
        var database = DatabaseAPI.Database;
        var session = DatabaseSessionManager.Instance.Current;
        return id switch
        {
            "coverage" => Record("overview", id, requestId, "Runtime Record Coverage", "Compiled records currently available to Mids",
                Group("coverage", "Runtime collections",
                [
                    ("Archetypes", Count(database.Classes)),
                    ("Powersets", Count(database.Powersets)),
                    ("Powers", Count(database.Power)),
                    ("Entities & pets", Count(database.Entities)),
                    ("Enhancements", Count(database.Enhancements)),
                    ("Invention sets", database.EnhancementSets.Count.ToString("N0")),
                    ("Recipes", Count(database.Recipes)),
                    ("Salvage", Count(database.Salvage))
                ])),
            "validation" => Record("overview", id, requestId, "Validation Diagnostics", "Diagnostics retained by the active runtime package",
                Group("validation", "Runtime diagnostics", [], Table("Diagnostics",
                    ["Severity", "Code", "Record", "Message"],
                    session.RuntimeDiagnostics.Take(250).Select(item => new[]
                    {
                        item.Severity.ToString(), item.Code, item.RecordKey, item.Message
                    })), session.RuntimeDiagnostics.Count == 0 ? "No runtime diagnostics are present." : null)),
            "revision" => Record("overview", id, requestId, "Revision & Provenance", "Package build and source identity",
                Group("revision", "Revision",
                [
                    ("Package version", session.Version),
                    ("Source revision", session.Manifest.SourceRevision),
                    ("Builder version", session.Manifest.BuilderVersion),
                    ("Runtime profile", session.Manifest.RuntimeProfileId),
                    ("Runtime fingerprint", session.RuntimeFingerprint),
                    ("Input digest", session.Manifest.InputDigestSha256)
                ])),
            _ => Record("overview", "identity", requestId, session.DisplayName,
                session.TrustKind == DatabaseTrustKind.CustomUnsigned ||
                session.DatabaseId.StartsWith("custom:", StringComparison.OrdinalIgnoreCase)
                    ? "Custom database · Editable"
                    : "Provider database · Save & Close updates this database",
                Group("identity", "Identity & lineage",
                [
                    ("Display name", session.DisplayName),
                    ("Database ID", session.DatabaseId),
                    ("Provider", session.Provider.ToString()),
                    ("Package version", session.Version),
                    ("Schema", session.Manifest.SchemaVersion.ToString(CultureInfo.InvariantCulture)),
                    ("Issue", session.Manifest.DatabaseIdentity.Issue.ToString(CultureInfo.InvariantCulture)),
                    ("Page", session.Manifest.DatabaseIdentity.ContentUnitNumber.ToString(CultureInfo.InvariantCulture)),
                    ("Database date", session.Manifest.DatabaseIdentity.DatabaseDate)
                ]))
        };
    }

    private static object BuildArchetypeRecord(int index, long requestId)
    {
        var archetype = ItemAt(DatabaseAPI.Database.Classes ?? [], index, "archetype");
        var hasProfile = DatabaseAPI.TryGetClassAttributeProfile(archetype.ClassName, out var profile);
        string Level50(string attribute, float legacyValue, Func<double, string> format, bool maxMax = false)
        {
            if (!hasProfile) return format(legacyValue);
            float value;
            var found = maxMax
                ? profile.TryGetMaxMax(attribute, 49, out value)
                : profile.TryGetMax(attribute, 49, out value);
            return found ? format(value) : "Missing in class profile";
        }

        string Channel50(string attribute, float legacyValue, Func<double, string> format, bool resistance)
        {
            if (!hasProfile) return format(legacyValue);
            float value;
            var found = resistance
                ? profile.TryGetResistanceMax(attribute, 49, out value)
                : profile.TryGetStrengthMax(attribute, 49, out value);
            return found ? format(value) : "Missing in class profile";
        }

        return Record("archetypes", index, requestId, archetype.DisplayName,
            archetype.Playable ? "Playable archetype" : "Internal archetype profile",
            Group("identity", "Identity",
            [
                ("Display name", archetype.DisplayName), ("Internal class", archetype.ClassName),
                ("Class type", archetype.ClassType.ToString()), ("Playable", YesNo(archetype.Playable)),
                ("Pet class", YesNo(archetype.Pet)), ("Column", archetype.Column.ToString(CultureInfo.InvariantCulture)),
                ("Primary group", archetype.PrimaryGroup), ("Secondary group", archetype.SecondaryGroup)
            ], note: archetype.DescLong),
            Group("limits", "Level-50 summary",
            [
                ("Hit points", Level50("hit_points", archetype.Hitpoints, value => value.ToString("N0"))),
                ("Hit-point cap", Level50("hit_points", archetype.HPCap, Number, maxMax: true)),
                ("Smashing damage strength cap", Channel50("damage_type.smashing", archetype.DamageCap, Percent, resistance: false)),
                ("Smashing damage resistance cap", Channel50("damage_type.smashing", archetype.ResCap, Percent, resistance: true)),
                ("Recharge cap", Level50("recharge_time", archetype.RechargeCap, Percent)),
                ("Regeneration cap", Level50("regeneration", archetype.RegenCap, Percent)),
                ("Recovery cap", Level50("recovery", archetype.RecoveryCap, Percent)),
                ("Perception cap", Level50("perception_radius", archetype.PerceptionCap, Number, maxMax: true))
            ], note: hasProfile
                ? "Values come from the named class profile at combat level 50. Edit class vectors in the reviewed source; flat archetype fields do not change planner caps."
                : "Legacy database without class vectors; scalar archetype values are used."),
            Group("origins", "Allowed origins", [], Table("Origins", ["Origin"], archetype.Origin.Select(value => new[] { value }))));
    }

    private static object BuildPowersetRecord(int index, long requestId)
    {
        var powerset = ItemAt(DatabaseAPI.Database.Powersets, index, "powerset");
        var powerRows = powerset.Powers.Where(power => power is not null).Select(power => new[]
        {
            power!.Available.ToString(CultureInfo.InvariantCulture), power.DisplayName, power.PowerType.ToString(), power.FullName
        });
        return Record("powersets", index, requestId, powerset.DisplayName, $"{powerset.SetType} powerset · {powerset.Powers.Length:N0} powers",
            Group("identity", "Identity",
            [
                ("Display name", powerset.DisplayName), ("Full name", powerset.FullName),
                ("Set name", powerset.SetName), ("Group", powerset.GroupName),
                ("Set type", powerset.SetType.ToString()), ("Archetype class", powerset.ATClass),
                ("Image", powerset.ImageName), ("Sub-name", powerset.SubName)
            ], note: powerset.Description),
            Group("powers", "Ordered powers", [], Table("Powers", ["Level", "Power", "Type", "Full name"], powerRows)),
            Group("links", "Links & exclusions",
            [
                ("Trunk set", powerset.UIDTrunkSet), ("Linked secondary", powerset.UIDLinkSecondary),
                ("Mutex sets", string.Join(", ", powerset.UIDMutexSets.Where(value => !string.IsNullOrWhiteSpace(value))))
            ]));
    }

    private static object BuildPowerRecord(int index, long requestId)
    {
        var power = ItemAt(DatabaseAPI.Database.Power, index, "power");
        var effects = power.Effects.Select((effect, effectIndex) => EffectCard(effect, effectIndex));
        return Record("powers", index, requestId, power.DisplayName, $"{power.PowerType} · available at level {Math.Max(0, power.Available)}",
            Group("identity", "Identity",
            [
                ("Display name", power.DisplayName), ("Full name", power.FullName),
                ("Stable key", power.StableKey), ("Group", power.GroupName),
                ("Powerset", power.SetName), ("Internal name", power.PowerName),
                ("Power type", power.PowerType.ToString()), ("Effect area", power.EffectArea.ToString()),
                ("Icon", power.IconName), ("Hidden in build picker", YesNo(power.HiddenPower))
            ], note: power.DescLong),
            Group("targeting", "Targeting & geometry",
            [
                ("Accuracy multiplier", Number(power.Accuracy)), ("Range", Feet(power.Range)),
                ("Secondary range", Feet(power.RangeSecondary)), ("Radius", Feet(power.Radius)),
                ("Arc", power.Arc == 0 ? "—" : $"{power.Arc}°"), ("Maximum targets", power.MaxTargets.ToString(CultureInfo.InvariantCulture)),
                ("Primary target", power.Target.ToString()), ("Secondary target", power.TargetSecondary.ToString()),
                ("Entities affected", power.EntitiesAffected.ToString()), ("Entities auto-hit", power.EntitiesAutoHit.ToString()),
                ("Attack vectors", power.AttackTypes.ToString()), ("Target requires line of sight", YesNo(power.TargetLoS))
            ]),
            Group("timing", "Activation & costing",
            [
                ("Endurance cost", Number(power.EndCost)), ("Recharge", Seconds(power.RechargeTime)),
                ("Base recharge", Seconds(power.BaseRechargeTime)),
                ("Cast time", Seconds(power.CastTimeReal)), ("Activation period", Seconds(power.ActivatePeriod)),
                ("Interrupt time", Seconds(power.InterruptTime)), ("Root time", Seconds(power.RootTime)),
                ("Charges", power.NumCharges.ToString(CultureInfo.InvariantCulture)), ("Usage time", power.UsageTime.ToString(CultureInfo.InvariantCulture)),
                ("Lifetime", power.LifeTime.ToString(CultureInfo.InvariantCulture)), ("Number allowed", power.NumAllowed.ToString(CultureInfo.InvariantCulture))
            ]),
            EffectGroup($"Effects ({power.Effects.Length:N0})", effects),
            Group("enhancements", "Enhancement rules",
            [
                ("Allowed classes", string.Join(", ", power.BoostsAllowed)),
                ("Allowed set types", string.Join(", ", power.SetTypes.Select(SetTypeName))),
                ("Typed restrictions", string.Join(", ", power.TypedEnhancementRestrictions.Select(item => item.ToString()))),
                ("Maximum slots", power.MaxBoosts),
                ("Ignore strength", YesNo(power.IgnoreStrength)),
                ("Click buff", YesNo(power.ClickBuff)),
                ("Variable input", power.VariableEnabled ? $"{power.VariableName}: {power.VariableMin}–{power.VariableMax}" : "None")
            ]),
            Group("requirements", "Requirements & planner behavior",
            [
                ("Required modes", power.ModesRequired.ToString()), ("Disallowed modes", power.ModesDisallowed.ToString()),
                ("Cast flags", power.CastFlags.ToString()), ("Recharge groups", string.Join(", ", power.RechargeGroups)),
                ("Cast through hold", YesNo(power.CastThroughHold)), ("Always toggle", YesNo(power.AlwaysToggle)),
                ("Mutex automatic", YesNo(power.MutexAuto)), ("Ignore mutex", YesNo(power.MutexIgnore)),
                ("Do not save", YesNo(power.DoNotSave)), ("Show in special picker", YesNo(power.ShowInSpecialPowerPicker)),
                ("Show stat toggle", YesNo(power.ShowStatToggle)), ("Include flag", YesNo(power.IncludeFlag))
            ]));
    }

    private static object BuildEntityRecord(int index, long requestId)
    {
        var entity = ItemAt(DatabaseAPI.Database.Entities, index, "entity");
        return Record("entities", index, requestId, Display(entity.DisplayName, entity.UID), entity.EntityType.ToString(),
            Group("identity", "Identity",
            [
                ("Display name", entity.DisplayName), ("Internal key", entity.UID),
                ("Entity type", entity.EntityType.ToString()), ("Class profile", entity.ClassName),
                ("Real pet", YesNo(entity.IsRealPet)), ("Pseudo-pet", YesNo(entity.IsPseudoPet))
            ]),
            Group("powersets", "Ordered powersets", [], Table("Powersets", ["Order", "Full name"],
                entity.PowersetFullName.Select((value, order) => new[] { (order + 1).ToString(), value }))),
            Group("upgrades", "Upgrade powers", [], Table("Upgrade powers", ["Order", "Full name"],
                entity.UpgradePowerFullName.Select((value, order) => new[] { (order + 1).ToString(), value }))),
            Group("tags", "Actor tags", [("Tags", string.Join(", ", entity.ActorTags))]));
    }

    private static object BuildEnhancementRecord(int index, long requestId)
    {
        var enhancement = ItemAt(DatabaseAPI.Database.Enhancements, index, "enhancement");
        var variant = EnhancementVariant(enhancement, index);
        var variantLabel = variant.HasValue ? SetVariantDisplayName(variant.Value) : "Not applicable";
        var linkedPower = enhancement.GetPower();
        var linkedPowerIndex = string.IsNullOrWhiteSpace(linkedPower?.FullName)
            ? -1
            : DatabaseAPI.NidFromUidPower(linkedPower.FullName);
        var rows = enhancement.Effect.Select((effect, effectIndex) => new[]
        {
            (effectIndex + 1).ToString(CultureInfo.InvariantCulture), effect.Mode.ToString(),
            effect.Mode == Enums.eEffMode.Enhancement ? ((Enums.eEnhance)effect.Enhance.ID).ToString() : effect.FX?.EffectType.ToString() ?? "—",
            Number(effect.Multiplier), effect.Schedule.ToString(), effect.BuffMode.ToString()
        });
        return Record("enhancements", index, requestId, enhancement.Name, enhancement.IsProc ? "Proc enhancement" : enhancement.TypeID.ToString(),
            Group("identity", "Identity",
            [
                ("Name", enhancement.Name), ("Short name", enhancement.ShortName),
                ("UID", enhancement.UID), ("Static index", enhancement.StaticIndex.ToString(CultureInfo.InvariantCulture)),
                ("Type", enhancement.TypeID.ToString()), ("Subtype", enhancement.SubTypeID.ToString(CultureInfo.InvariantCulture)),
                ("Variant", variantLabel), ("Set UID", enhancement.UIDSet), ("Image", enhancement.Image)
            ], note: enhancement.Desc),
            Group("availability", "Availability",
            [
                ("Level range", EnhancementLevelRange(enhancement)),
                ("Unique", YesNo(enhancement.Unique)), ("Superior", YesNo(enhancement.Superior)),
                ("Scalable", YesNo(enhancement.IsScalable)), ("Proc", YesNo(enhancement.IsProc)),
                ("Effect chance", Percent(enhancement.EffectChance)), ("Recipe", enhancement.RecipeName)
            ]),
            RelatedGroup("power-data", "Power Data",
            [
                ("Linked power", linkedPower is null ? "No associated power" : Display(linkedPower.DisplayName, linkedPower.FullName)),
                ("Full name", linkedPower?.FullName ?? "—"),
                ("Status", linkedPowerIndex >= 0 ? "Available in this database" : "No navigable database power")
            ], linkedPowerIndex >= 0 ? "powers" : null,
                linkedPowerIndex >= 0 ? linkedPowerIndex.ToString(CultureInfo.InvariantCulture) : null,
                "View linked power data",
                "The linked boost power contains the enhancement payload used by the planner."),
            Group("effects", $"Modifier and special effects ({enhancement.Effect.Length:N0})", [],
                Table("Effects", ["#", "Mode", "Attribute/effect", "Multiplier", "Schedule", "Direction"], rows)));
    }

    private static object BuildEnhancementSetRecord(int index, long requestId)
    {
        var set = ItemAt(DatabaseAPI.Database.EnhancementSets, index, "enhancement set");
        var projection = DatabaseAPI.GetEnhancementSetProjection(index);
        var variants = projection.AvailableVariants
            .OrderBy(DatabaseAPI.GetSetVariantSortKey)
            .ToArray();
        var members = variants.SelectMany(variant => projection.VisiblePieces
            .Where(piece => piece.Variants.ContainsKey(variant))
            .Select(piece =>
            {
                var enhancement = DatabaseAPI.Database.Enhancements[piece.Variants[variant]];
                var variantLabel = SetVariantDisplayName(variant);
                return new[]
                {
                    (piece.PieceIndex + 1).ToString(CultureInfo.InvariantCulture),
                    piece.DisplayLabel, variantLabel,
                    enhancement.IsProc ? "Proc" : "Enhancement"
                };
            }));
        return Record("sets", index, requestId, Display(set.DisplayName, set.Uid),
            $"Invention set · {projection.VisiblePieces.Count:N0} pieces · {variants.Length:N0} variants",
            Group("identity", "Identity",
            [
                ("Display name", set.DisplayName), ("Short name", set.ShortName), ("UID", set.Uid),
                ("Set category", SetTypeName(set.SetType)), ("Level range", $"{set.LevelMin}–{set.LevelMax}"),
                ("Available variants", SetVariantSummary(variants)),
                ("Image", set.Image), ("PvE bonuses", set.Bonus.Length.ToString("N0")),
                ("Special/PvP bonuses", set.SpecialBonus.Length.ToString("N0"))
            ], note: set.Desc),
            Group("members", "Set members", [], Table("Members", ["Piece", "Enhancement", "Variant", "Kind"], members)),
            Group("bonuses", "PvE set bonuses", [], Table("PvE bonuses", ["Pieces", "Mode", "Description", "Linked powers"],
                BonusRows(set.Bonus))),
            Group("special-bonuses", "PvP & special bonuses", [], Table("PvP and special bonuses", ["Pieces", "Mode", "Description", "Linked powers"],
                BonusRows(set.SpecialBonus))));
    }

    private static IEnumerable<string[]> BonusRows(IEnumerable<EnhancementSet.BonusItem> bonuses) => bonuses
        .Where(item => item.Special >= 0 || item.Slotted > 0 || item.Name.Length > 0 || !string.IsNullOrWhiteSpace(item.AltString))
        .Select(item => new[]
        {
            item.Slotted > 0 ? item.Slotted.ToString(CultureInfo.InvariantCulture) : "—",
            item.PvMode.ToString(),
            Display(item.AltString, item.Special >= 0 ? $"Special #{item.Special}" : "Linked bonus"),
            item.Name.Length == 0 ? "—" : string.Join(", ", item.Name)
        });

    private static object BuildRecipeRecord(int index, long requestId)
    {
        var database = DatabaseAPI.Database;
        var recipe = ItemAt(database.Recipes, index, "recipe");
        var levels = recipe.Item.Select(item => new[]
        {
            (item.Level + 1).ToString(CultureInfo.InvariantCulture), item.BuyCost.ToString("N0"),
            item.CraftCost.ToString("N0"), item.BuyCostM.ToString("N0"), item.CraftCostM.ToString("N0"),
            RecipeIngredientCount(item).ToString(CultureInfo.InvariantCulture), RecipeEntryStatus(item, database.Salvage)
        });
        var ingredients = RecipeIngredientRows(recipe, database.Salvage).ToArray();
        var enhancement = recipe.EnhIdx >= 0 && recipe.EnhIdx < database.Enhancements.Length
            ? database.Enhancements[recipe.EnhIdx].Name
            : Display(recipe.Enhancement, "None");
        return Record("recipes", index, requestId, Display(recipe.ExternalName, recipe.InternalName), $"{recipe.Rarity} recipe",
            Group("identity", "Identity",
            [
                ("External name", recipe.ExternalName), ("Internal name", recipe.InternalName),
                ("Creates enhancement", enhancement), ("Enhancement UID", recipe.Enhancement),
                ("Rarity", recipe.Rarity.ToString()), ("Generic", YesNo(recipe.IsGeneric)),
                ("Virtual", YesNo(recipe.IsVirtual)), ("Hidden", YesNo(recipe.IsHidden))
            ]),
            Group("levels", $"Level entries ({recipe.Item.Length:N0})", [],
                Table("Level entries",
                    ["Level", "Buy cost", "Craft cost", "Merit buy cost", "Merit craft cost", "Ingredients", "Status"],
                    levels)),
            Group("ingredients", $"Ingredients ({ingredients.Length:N0})", [],
                Table("Ingredients by recipe level", ["Level", "Salvage", "Quantity", "Rarity", "Origin", "Reference"], ingredients),
                ingredients.Length == 0 ? "This recipe has no ingredient assignments." : null));
    }

    private static object BuildSalvageRecord(int index, long requestId)
    {
        var database = DatabaseAPI.Database;
        var salvage = ItemAt(database.Salvage, index, "salvage");
        var usage = database.Recipes.SelectMany(recipe => recipe.Item.SelectMany(entry =>
            Enumerable.Range(0, Math.Max(entry.Salvage.Length, entry.SalvageIdx.Length))
                .Where(slot => IngredientMatches(entry, slot, index, salvage.InternalName))
                .Select(slot => new[]
                {
                    Display(recipe.ExternalName, recipe.InternalName),
                    (entry.Level + 1).ToString(CultureInfo.InvariantCulture),
                    IngredientCount(entry, slot).ToString(CultureInfo.InvariantCulture),
                    (slot + 1).ToString(CultureInfo.InvariantCulture),
                    recipe.InternalName
                }))).ToArray();
        return Record("salvage", index, requestId, Display(salvage.ExternalName, salvage.InternalName), $"{salvage.Rarity} {salvage.Origin} salvage",
            Group("identity", "Identity",
            [
                ("External name", salvage.ExternalName), ("Internal name", salvage.InternalName),
                ("Rarity", salvage.Rarity.ToString()), ("Origin", salvage.Origin.ToString()),
                ("Minimum level", (salvage.LevelMin + 1).ToString(CultureInfo.InvariantCulture)),
                ("Maximum level", (salvage.LevelMax + 1).ToString(CultureInfo.InvariantCulture))
            ]),
            Group("usage", $"Recipe usage ({usage.Length:N0})", [],
                Table("Recipes using this salvage", ["Recipe", "Level", "Quantity", "Ingredient slot", "Recipe key"], usage),
                usage.Length == 0
                    ? "No recipe entries reference this salvage."
                    : $"All {usage.Length:N0} displayed recipe references resolve to this salvage identity."));
    }

    private static IEnumerable<string[]> RecipeIngredientRows(Recipe recipe, IReadOnlyList<Salvage> salvage)
    {
        foreach (var entry in recipe.Item)
        {
            var slots = Math.Max(entry.Salvage.Length, Math.Max(entry.SalvageIdx.Length, entry.Count.Length));
            for (var slot = 0; slot < slots; slot++)
            {
                var sourceName = slot < entry.Salvage.Length ? entry.Salvage[slot] : string.Empty;
                var salvageIndex = slot < entry.SalvageIdx.Length ? entry.SalvageIdx[slot] : -1;
                var resolved = salvageIndex >= 0 && salvageIndex < salvage.Count
                    ? salvage[salvageIndex]
                    : salvage.FirstOrDefault(item => item.InternalName.Equals(sourceName, StringComparison.OrdinalIgnoreCase));
                var count = IngredientCount(entry, slot);
                if (count <= 0 && resolved is null && string.IsNullOrWhiteSpace(sourceName)) continue;
                yield return
                [
                    (entry.Level + 1).ToString(CultureInfo.InvariantCulture),
                    resolved is null ? Display(sourceName, "(missing salvage)") : Display(resolved.ExternalName, resolved.InternalName),
                    count.ToString(CultureInfo.InvariantCulture),
                    resolved?.Rarity.ToString() ?? "—",
                    resolved?.Origin.ToString() ?? "—",
                    resolved is null ? $"Unresolved · {sourceName}" : $"#{salvageIndex} · {resolved.InternalName}"
                ];
            }
        }
    }

    private static int RecipeIngredientCount(Recipe.RecipeEntry entry)
    {
        var slots = Math.Max(entry.Salvage.Length, Math.Max(entry.SalvageIdx.Length, entry.Count.Length));
        return Enumerable.Range(0, slots).Count(slot =>
            IngredientCount(entry, slot) > 0 ||
            slot < entry.SalvageIdx.Length && entry.SalvageIdx[slot] >= 0 ||
            slot < entry.Salvage.Length && !string.IsNullOrWhiteSpace(entry.Salvage[slot]));
    }

    private static string RecipeEntryStatus(Recipe.RecipeEntry entry, IReadOnlyList<Salvage> salvage)
    {
        var slots = Math.Max(entry.Salvage.Length, Math.Max(entry.SalvageIdx.Length, entry.Count.Length));
        var invalid = Enumerable.Range(0, slots).Any(slot =>
        {
            var sourceName = slot < entry.Salvage.Length ? entry.Salvage[slot] : string.Empty;
            var salvageIndex = slot < entry.SalvageIdx.Length ? entry.SalvageIdx[slot] : -1;
            var populated = IngredientCount(entry, slot) > 0 || salvageIndex >= 0 || !string.IsNullOrWhiteSpace(sourceName);
            return populated &&
                   !(salvageIndex >= 0 && salvageIndex < salvage.Count) &&
                   !salvage.Any(item => item.InternalName.Equals(sourceName, StringComparison.OrdinalIgnoreCase));
        });
        return invalid ? "Unresolved salvage" : "Valid";
    }

    private static int IngredientCount(Recipe.RecipeEntry entry, int slot) =>
        slot >= 0 && slot < entry.Count.Length ? entry.Count[slot] : 0;

    private static bool IngredientMatches(Recipe.RecipeEntry entry, int slot, int salvageIndex, string internalName) =>
        (slot < entry.SalvageIdx.Length && entry.SalvageIdx[slot] == salvageIndex ||
         slot < entry.Salvage.Length && entry.Salvage[slot].Equals(internalName, StringComparison.OrdinalIgnoreCase)) &&
        IngredientCount(entry, slot) > 0;

    private static object BuildClassAttributeRecord(string id, long requestId)
    {
        if (!DatabaseAPI.Database.ClassAttributes.TryGetValue(id, out var table))
            throw new InvalidDataException($"The selected class attribute table '{id}' is no longer available.");

        return Record("class-attributes", id, requestId, Display(table.DisplayName, table.ClassName),
            table.Playable ? "Playable archetype attribute tables" : "Non-playable class attribute tables",
            Group("identity", "Identity",
            [
                ("Class name", table.ClassName), ("Display name", table.DisplayName),
                ("Playable", YesNo(table.Playable)), ("Primary category", table.PrimaryCategory),
                ("Secondary category", table.SecondaryCategory)
            ]),
            AttributeScalarGroup("base", "Base", table.Base),
            AttributeScalarGroup("min", "Min", table.Min),
            AttributeLeveledGroup("max", "Max", table.Max),
            AttributeLeveledGroup("max-max", "MaxMax", table.MaxMax),
            AttributeScalarGroup("strength-min", "Strength Min", table.StrengthMin),
            AttributeLeveledGroup("strength-max", "Strength Max", table.StrengthMax),
            AttributeScalarGroup("resistance-min", "Resistance Min", table.ResistanceMin),
            AttributeLeveledGroup("resistance-max", "Resistance Max", table.ResistanceMax),
            AttributeScalarGroup("diminishing-strength", "Diminishing Strength", table.DiminishingStrength),
            AttributeScalarGroup("diminishing-strength-outer", "Diminishing Strength Outer", table.DiminishingStrengthOuter),
            AttributeScalarGroup("diminishing-current", "Diminishing Current", table.DiminishingCurrent),
            AttributeScalarGroup("diminishing-current-outer", "Diminishing Current Outer", table.DiminishingCurrentOuter),
            AttributeScalarGroup("diminishing-resistance", "Diminishing Resistance", table.DiminishingResistance),
            AttributeScalarGroup("diminishing-resistance-outer", "Diminishing Resistance Outer", table.DiminishingResistanceOuter),
            AttributeLeveledGroup("named-tables", "Named Tables", table.NamedTables, "Named table"));
    }

    private static object AttributeScalarGroup(string id, string title, IReadOnlyDictionary<string, float> values) =>
        Group(id, title, [], Table(title, ["Attribute", "Value"], values
            .OrderBy(item => item.Key, StringComparer.OrdinalIgnoreCase)
            .Select(item => new[] { item.Key, Number(item.Value) }), workspace: true));

    private static object AttributeLeveledGroup(
        string id,
        string title,
        IReadOnlyDictionary<string, float[]> values,
        string rowHeading = "Attribute")
    {
        var levelCount = values.Values.Select(item => item.Length).DefaultIfEmpty(0).Max();
        var headers = new string[levelCount + 1];
        headers[0] = rowHeading;
        for (var level = 1; level <= levelCount; level++)
            headers[level] = level.ToString(CultureInfo.InvariantCulture);

        var rows = values
            .OrderBy(item => item.Key, StringComparer.OrdinalIgnoreCase)
            .Select(item =>
            {
                var row = new string[levelCount + 1];
                row[0] = item.Key;
                for (var levelIndex = 0; levelIndex < levelCount; levelIndex++)
                    row[levelIndex + 1] = levelIndex < item.Value.Length ? Number(item.Value[levelIndex]) : "—";
                return row;
            });
        return Group(id, title, [], Table(title, headers, rows, matrix: true, workspace: true));
    }

    private static object BuildGlobalChanceModifierRecord(int index, long requestId)
    {
        var modifier = ItemAt(DatabaseAPI.Database.EffectIds, index, "global chance modifier");
        return Record("gcm", index, requestId, modifier, "Global chance modifier",
            Group("identity", "Modifier", [("Identifier", modifier), ("Order", (index + 1).ToString(CultureInfo.InvariantCulture))],
                note: "This identifier marks imported effects that use the server's global-chance modifier behavior."));
    }

    private static object BuildRuleRecord(string id, long requestId)
    {
        var database = DatabaseAPI.Database;
        var session = DatabaseSessionManager.Instance.Current;
        var profile = session.StaticPlannerProfile;
        var serverData = id == "server" ? session.RuntimeServerData : null;
        return id switch
        {
            "class-attributes" => Record("rules", id, requestId, "Class Attributes", "Imported archetype attribute tables",
                Group("tables", "Available tables", [], Table("Class attributes", ["Key", "Display name"],
                    database.ClassAttributes.OrderBy(item => item.Key).Take(300)
                        .Select(item => new[] { item.Key, item.Value.DisplayName })) )),
            "planner" => Record("rules", id, requestId, "Static Planner Profile", "Explicit non-simulated encounter assumptions",
                Group("identity", "Profile",
                [
                    ("Profile ID", profile.ProfileId),
                    ("Enemy-level range", $"{profile.MinimumEnemyRelativeLevel} through +{profile.MaximumEnemyRelativeLevel}"),
                    ("Target accuracy scaling", YesNo(profile.AppliesTargetAccuracyScaling)),
                    ("Target magnitude scaling", YesNo(profile.AppliesTargetMagnitudeScaling)),
                    ("Target duration scaling", YesNo(profile.AppliesTargetDurationScaling)),
                    ("Team-size combat bands", YesNo(profile.AppliesTeamSizeCombatBands))
                ]),
                Group("curve", "Relative-level base ToHit", [], Table("ToHit curve", ["Relative level", "Base ToHit"],
                    profile.RelativeLevelToHitCurve.Select(point => new[]
                    {
                        Signed(point.RelativeLevel), Percent(point.BaseToHit)
                    })))),
            "server" => Record("rules", id, requestId, "Base Planner Values", "Provider server values used by Mids",
                Group("base", "Base values",
                [
                    ("Base ToHit", Percent(serverData!.BaseToHit)),
                    ("Base run speed", Number(serverData!.BaseRunSpeed)),
                    ("Base fly speed", Number(serverData!.BaseFlySpeed)),
                    ("Base jump speed", Number(serverData!.BaseJumpSpeed)),
                    ("Base perception", Number(serverData!.BasePerception)),
                    ("Maximum slots", serverData!.MaxSlots.ToString(CultureInfo.InvariantCulture))
                ])),
            "progression" => Record("rules", id, requestId, "Level & Slot Progression", "Compiled build progression contract",
                Group("coverage", "Coverage",
                [
                    ("Level records", database.Levels.Length.ToString("N0")),
                    ("Main-power rows", database.Levels_MainPowers.Length.ToString("N0")),
                    ("Owned-level rows", database.BuildProgressionMetadata.PowerOwnedLevels.Count.ToString("N0"))
                ])),
            "origins" => Record("rules", id, requestId, "Origins", "Provider origin and enhancement-grade identities",
                Group("origins", "Origins", [], Table("Origins", ["Name", "Enhancement grades"],
                    database.Origins.Select(origin => new[] { origin.Name, string.Join(", ", origin.Grades) })))),
            _ => Record("rules", "combat", requestId, "Combat Modifiers", "Player-facing relative-level tables",
                Group("status", "Runtime table status",
                [
                    ("Combat modifier tables", DatabaseAPI.HasCombatModifierTables() ? "Available" : "Not supplied"),
                    ("Provider", session.Provider.ToString()),
                    ("Runtime profile", session.Manifest.RuntimeProfileId),
                    ("Planner scope", "Player powers in a static encounter context")
                ]))
        };
    }

    private static object BuildAssetRecord(int index, long requestId)
    {
        var path = ItemAt(AssetManager.CurrentSession.IndexedImagePaths, index, "image asset");
        return Record("assets", index, requestId, Path.GetFileName(path), "Database image asset",
            Group("identity", "Image identity",
            [
                ("Image key", Path.GetFileName(path)), ("Category", AssetCategory(path)),
                ("Source", AssetSource(path)), ("Dimensions", ImageDimensions(path)),
                ("File size", File.Exists(path) ? FormatBytes(new FileInfo(path).Length) : "Missing"),
                ("Location", path)
            ]));
    }

    private object BuildCompatibilityRecord(string id, long requestId)
    {
        var session = DatabaseSessionManager.Instance.Current;
        var entries = _editSession?.SourcePackage.LegacyCompatibility.Entries ?? session.LegacyCompatibility.Entries;
        var aliases = _editSession?.SourcePackage.Aliases ?? session.Aliases;
        var parts = id.Split(':', 2);
        if (parts.Length != 2 || !int.TryParse(parts[1], out var index))
            throw new InvalidDataException("The selected compatibility record is invalid.");
        if (parts[0] == "alias")
        {
            var alias = ItemAt(aliases, index, "provider alias");
            return Record("compatibility", id, requestId, alias.SourceKey, "Provider alias",
                Group("legacy-reference", "Legacy Reference",
                [
                    ("Record type", "Provider Alias"), ("Legacy static index", "Not supplied · optional"),
                    ("Source provider", alias.SourceProvider.ToString()), ("Legacy full identity", alias.SourceKey),
                    ("Entry ownership", "Reviewed / custom-authored")
                ]),
                Group("resolution", "Resolution",
                [
                    ("Current target", CompatibilityTargetDisplay(alias.TargetKey)),
                    ("Current canonical target", alias.TargetKey), ("Target provider", alias.TargetProvider.ToString()),
                    ("Status", "Resolved"), ("Resolution method", "Reviewed provider alias")
                ]),
                Group("evidence", "Planner Use & Evidence",
                [
                    ("Applicability", "Build reference translation"), ("Entry ownership", "Reviewed / custom-authored"),
                    ("Reason", alias.Reason)
                ]));
        }

        var entry = ItemAt(entries, index, "legacy compatibility entry");
        return Record("compatibility", id, requestId, Display(entry.LegacyFullName, entry.LegacyName),
            $"{CompatibilityKindDisplay(entry.Kind)} · {CompatibilityStatusDisplay(entry.Status)}",
            Group("legacy-reference", "Legacy Reference",
            [
                ("Record type", CompatibilityKindDisplay(entry.Kind)),
                ("Legacy static index", entry.StaticIndex?.ToString(CultureInfo.InvariantCulture) ?? "Not supplied · optional"),
                ("Legacy name", entry.LegacyName), ("Legacy full identity", entry.LegacyFullName),
                ("Entry ownership", IsReviewedResolution(entry.ResolutionMethod)
                    ? "Reviewed / custom-authored"
                    : "Builder-generated")
            ]),
            Group("resolution", "Resolution",
            [
                ("Current target", CompatibilityTargetDisplay(entry.TargetDataKey)),
                ("Current canonical target", Display(entry.TargetDataKey, "No current target")),
                ("Status", CompatibilityStatusDisplay(entry.Status)),
                ("Resolution method", CompatibilityMethodDisplay(entry.ResolutionMethod)),
                ("Original target", entry.OriginalTarget)
            ]),
            Group("evidence", "Planner Use & Evidence",
            [
                ("Applicability", CompatibilityApplicabilityDisplay(entry.Applicability)),
                ("Applicability evidence", entry.ApplicabilityEvidence),
                ("Reason", entry.Reason), ("Source", entry.Provenance.SourcePath),
                ("Source line", entry.SourceLine.ToString(CultureInfo.InvariantCulture))
            ]));
    }

    private static object BuildHistoricalEpochRecord(int index, long requestId)
    {
        var epoch = ItemAt(DatabaseSessionManager.Instance.Current.LegacyCompatibility.GetHistoricalEpochs(), index,
            "historical database epoch");
        var identities = epoch.Powers.Select(item => new[]
            {
                "Power", item.StaticIndex.ToString(CultureInfo.InvariantCulture), item.LegacyUid, item.DisplayName
            })
            .Concat(epoch.Enhancements.Select(item => new[]
            {
                "Enhancement", item.StaticIndex.ToString(CultureInfo.InvariantCulture), item.LegacyUid, item.DisplayName
            }));
        var evidence = epoch.Evidence.Select(item => new[]
        {
            item.BuildVersion, item.SourceRevision, item.I12Sha256, item.EnhDbSha256
        });
        return Record("compatibility-epochs", index, requestId, epoch.EpochId, "Historical static-index layout",
            Group("identity", "Epoch Identity",
            [
                ("Epoch ID", epoch.EpochId), ("Sort version", epoch.SortVersion),
                ("Build tags", string.Join(", ", epoch.BuildVersions)),
                ("Covers earlier versions", YesNo(epoch.CoversEarlierVersions)),
                ("Power layout digest", epoch.PowerLayoutDigest),
                ("Enhancement layout digest", epoch.EnhancementLayoutDigest)
            ]),
            Group("identities", $"Imported Index Identities ({epoch.Powers.Count + epoch.Enhancements.Count:N0})", [],
                Table("Imported index identities", ["Kind", "Static Index", "Historical Full Identity", "Display Name"], identities),
                "An epoch first translates an old numeric index into its historical full identity. The normal translation resolver then maps that identity to the current canonical target."),
            Group("evidence", $"Epoch Evidence ({epoch.Evidence.Count:N0})", [],
                Table("Source evidence", ["Build Version", "Source Revision", "Power Layout SHA-256", "Enhancement Layout SHA-256"], evidence)));
    }

    private static object Record(string section, object id, long requestId, string title, string subtitle, params object[] groups) => new
    {
        type = "recordData",
        requestId,
        section,
        id = Convert.ToString(id, CultureInfo.InvariantCulture),
        title,
        subtitle,
        icon = RuntimeImageUrl(section, Convert.ToString(id, CultureInfo.InvariantCulture) ?? string.Empty),
        editor = BuildRecordEditor(section, Convert.ToString(id, CultureInfo.InvariantCulture) ?? string.Empty),
        groups
    };

    private static object Group(
        string id,
        string title,
        IEnumerable<(string Label, string Value)> fields,
        object? table = null,
        string? note = null) => new
    {
        id,
        title,
        fields = fields.Select(field => new { label = field.Label, value = field.Value }).ToArray(),
        table,
        note
    };

    private static object RelatedGroup(
        string id,
        string title,
        IEnumerable<(string Label, string Value)> fields,
        string? relatedSection,
        string? relatedId,
        string relatedLabel,
        string? note = null) => new
    {
        id,
        title,
        fields = fields.Select(field => new { label = field.Label, value = field.Value }).ToArray(),
        table = (object?)null,
        note,
        related = relatedSection is null || relatedId is null
            ? null
            : new { section = relatedSection, id = relatedId, label = relatedLabel }
    };

    private static object EffectGroup(string title, IEnumerable<object> effects) => new
    {
        id = "effects",
        title,
        fields = Array.Empty<object>(),
        table = (object?)null,
        note = (string?)null,
        effects = effects.ToArray()
    };

    private static object EffectCard(IEffect effect, int effectIndex) => new
    {
        index = effectIndex + 1,
        kind = effect.EffectType.ToString(),
        detail = EffectDetail(effect),
        outcome = EffectOutcome(effect),
        reference = EffectReference(effect),
        chance = EffectChance(effect),
        recipient = effect.ToWho.ToString(),
        mode = effect.PvMode.ToString(),
        condition = Display(effect.ConditionIdentity, "Always"),
        source = Display(effect.OmniSource, "Runtime"),
        requiresToHit = effect.RequiresToHitCheck,
        cancelOnMiss = effect.CancelOnMiss,
        technical = new[]
        {
            new { label = "Stored magnitude", value = Number(effect.nMagnitude) },
            new { label = "Scale", value = Number(effect.Scale) },
            new { label = "Modifier table", value = Display(effect.ModifierTable, "None") },
            new { label = "Attribute mode", value = effect.AttribType.ToString() },
            new { label = "Aspect", value = effect.Aspect.ToString() },
            new { label = "Stored duration", value = Seconds(effect.nDuration) },
            new { label = "Ticks", value = effect.Ticks.ToString(CultureInfo.InvariantCulture) },
            new { label = "Delay", value = Seconds(effect.DelayedTime) },
            new { label = "Base probability", value = Number(effect.BaseProbability) },
            new { label = "Procs per minute", value = Number(effect.ProcsPerMinute) },
            new { label = "Effect ID", value = Display(effect.EffectId, "None") },
            new { label = "Reward", value = Display(effect.Reward, "None") },
            new { label = "Stacking", value = effect.Stacking.ToString() },
            new { label = "Buffable", value = YesNo(effect.Buffable) },
            new { label = "Resistible", value = YesNo(effect.Resistible) },
            new { label = "Ignores ED", value = YesNo(effect.IgnoreED) },
            new { label = "Ignores strength", value = YesNo(effect.IgnoreStrength) },
            new { label = "Ignores scaling", value = YesNo(effect.IgnoreScaling) },
            new { label = "Magnitude expression", value = Display(effect.Expressions?.Magnitude ?? string.Empty, "None") },
            new { label = "Duration expression", value = Display(effect.Expressions?.Duration ?? string.Empty, "None") },
            new { label = "Probability expression", value = Display(effect.Expressions?.Probability ?? string.Empty, "None") },
            new { label = "Suppression", value = effect.Suppression.ToString() }
        }
    };

    private static object? EffectReference(IEffect effect)
    {
        var (section, label) = effect.EffectType switch
        {
            Enums.eEffectType.GrantPower => ("powers", "View granted power"),
            Enums.eEffectType.ExecutePower => ("powers", "View executed power"),
            Enums.eEffectType.EntCreate or Enums.eEffectType.EntCreate_x => ("entities", "View summoned entity"),
            _ => (null, null)
        };
        if (section is null) return null;

        // Summon is the referenced UID. PowerFullName identifies the owning power,
        // while nSummon is a derived index that can be stale in an edited draft.
        var uid = effect.Summon?.Trim() ?? string.Empty;
        var index = string.IsNullOrEmpty(uid) ? -1 : section == "powers"
            ? DatabaseAPI.NidFromUidPower(uid)
            : DatabaseAPI.NidFromUidEntity(uid);
        var name = index < 0 ? uid : section == "powers"
            ? Display(DatabaseAPI.Database.Power[index].DisplayName, uid)
            : Display(DatabaseAPI.Database.Entities[index].DisplayName, uid);
        var summonedPowers = section == "entities" && index >= 0
            ? SummonedPowerReferences(DatabaseAPI.Database.Entities[index])
            : [];
        return new
        {
            section,
            id = index < 0 ? null : index.ToString(CultureInfo.InvariantCulture),
            label,
            name,
            uid,
            kind = effect.EffectType.ToString(),
            powers = summonedPowers
        };
    }

    private static object[] SummonedPowerReferences(SummonedEntity entity)
    {
        // GetPowers excludes pseudo powers and keeps upgrade requirements separate
        // from powers actually assigned to the summoned actor.
        return entity.GetPowers().Keys
            .Select(power => power.FullName)
            .Where(uid => !string.IsNullOrWhiteSpace(uid))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Select(uid => (Uid: uid, Index: DatabaseAPI.NidFromUidPower(uid)))
            .Where(target => target.Index >= 0)
            .Select(target => (object)new
            {
                section = "powers",
                id = target.Index.ToString(CultureInfo.InvariantCulture),
                label = "View power",
                name = Display(DatabaseAPI.Database.Power[target.Index].DisplayName, target.Uid),
                uid = target.Uid
            })
            .ToArray();
    }

    private static object Table(
        string title,
        string[] headers,
        IEnumerable<string[]> rows,
        bool matrix = false,
        bool workspace = false) => new
    {
        title,
        headers,
        rows = rows.ToArray(),
        matrix,
        workspace
    };

    private static T ItemAt<T>(IReadOnlyList<T> items, int index, string kind)
    {
        if (index < 0 || index >= items.Count || items[index] is null)
            throw new InvalidDataException($"The selected {kind} is no longer available.");
        return items[index]!;
    }

    private static int ParseIndex(string value) =>
        int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var index)
            ? index
            : throw new InvalidDataException("The selected database record has an invalid index.");

    private static string SetTypeName(int index)
    {
        var values = DatabaseAPI.Database.SetTypeStringLong;
        return index >= 0 && index < values.Length ? values[index] : index.ToString(CultureInfo.InvariantCulture);
    }

    private static string EffectDetail(IEffect effect)
    {
        if (effect.DamageType != Enums.eDamage.None) return effect.DamageType.ToString();
        if (effect.MezType != Enums.eMez.None) return effect.MezType.ToString();
        if (!string.IsNullOrWhiteSpace(effect.Summon)) return effect.Summon;
        if (!string.IsNullOrWhiteSpace(effect.PowerFullName)) return effect.PowerFullName;
        return effect.ETModifies == Enums.eEffectType.None ? "—" : effect.ETModifies.ToString();
    }

    private static string EffectOutcome(IEffect effect)
    {
        var preview = (IEffect)effect.Clone();
        preview.Probability = 1f;
        preview.ProcsPerMinute = 0f;
        preview.Expressions.Probability = string.Empty;
        preview.PvMode = Enums.ePvX.Any;
        preview.ToWho = Enums.eToWho.Unspecified;
        preview.RequiresToHitCheck = false;
        preview.CancelOnMiss = false;

        var outcome = preview.BuildEffectString(
            true,
            string.Empty,
            false,
            false,
            false,
            false,
            true,
            false,
            true);
        return string.Join(" · ", outcome
            .Split(["\r\n", "\n"], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));
    }

    private static string EffectChance(IEffect effect)
    {
        if (!string.IsNullOrWhiteSpace(effect.Expressions?.Probability))
        {
            return $"Variable chance · base {Percent(effect.BaseProbability)}";
        }

        if (effect.ProcsPerMinute > 0)
        {
            return $"{Number(effect.ProcsPerMinute)} PPM";
        }

        return $"{Percent(Math.Clamp(effect.BaseProbability, 0f, 1f))} chance";
    }

    private static string Serialize(object payload) => JsonSerializer.Serialize(payload, MessageJson);
    private static string Display(string preferred, string fallback) => string.IsNullOrWhiteSpace(preferred) ? fallback : preferred;
    private static string YesNo(bool value) => value ? "Yes" : "No";
    private static string Number(double value) => value.ToString("0.###", CultureInfo.InvariantCulture);
    private static string Percent(double value) => $"{value * 100:0.###}%";
    private static string Feet(double value) => value <= 0 ? "—" : $"{value:0.###} ft";
    private static string Seconds(double value) => value <= 0 ? "—" : $"{value:0.###} s";
    private static string Signed(int value) => value > 0 ? $"+{value}" : value.ToString(CultureInfo.InvariantCulture);
    private static string Count<T>(IReadOnlyCollection<T>? values) => (values?.Count ?? 0).ToString("N0");
    private static string FormatBytes(long value) => value switch
    {
        >= 1024L * 1024L => $"{value / (1024d * 1024d):0.##} MiB",
        >= 1024L => $"{value / 1024d:0.##} KiB",
        _ => $"{value:N0} bytes"
    };
}
