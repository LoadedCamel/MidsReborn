using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using MidsReborn.Data;
using MidsReborn.UpdateCore;

namespace MidsReborn.Packager;

public partial class MainWindow : Window
{
    private ReleaseIdentity? _identity;
    private bool _ready;

    public MainWindow()
    {
        InitializeComponent();
        var repository = ReleasePackageBuilder.FindRepository();
        if (repository is not null)
        {
            RepositoryBox.Text = repository;
            ProvidersBox.Text = Path.Combine(repository, "ProviderDatabases");
            OutputBox.Text = Path.Combine(repository, "artifacts", "release-files");
            PackageFolderBox.Text = OutputBox.Text;
            InstallationRepositoryBox.Text = repository;
            InstallationPackageFolderBox.Text = OutputBox.Text;
            InstallationProvidersBox.Text = ProvidersBox.Text;
            InstallationOutputBox.Text = Path.Combine(repository, "artifacts", "installation-files");
            SelectRepositorySigningKey(repository);
        }
        TrustedKeyText.Text = string.Join(Environment.NewLine, TrustedReleaseManifestKeyRegistry.KeyIds) +
            Environment.NewLine + "Newly registered keys appear here after rebuilding and restarting Packager.";
        _ready = true;
        UpdateManifestHistory();
        Opened += async (_, _) =>
        {
            await RefreshIdentityAsync();
            await RefreshProvidersAsync();
        };
    }

    private T Control<T>(string name) where T : Control => this.FindControl<T>(name)
        ?? throw new InvalidOperationException($"Missing packager control {name}.");

    private void SelectRepositorySigningKey(string repository, string? previousRepository = null)
    {
        var defaultKey = Path.Combine(repository,
            ManifestKeyService.LocalKeyFolderName, "mids-update-private.pem");
        NewPrivateKeyBox.Text = defaultKey;
        var previousDefault = previousRepository is null ? null : Path.Combine(previousRepository,
            ManifestKeyService.LocalKeyFolderName, "mids-update-private.pem");
        if (string.IsNullOrWhiteSpace(PrivateKeyBox.Text) ||
            string.Equals(PrivateKeyBox.Text, previousDefault, StringComparison.OrdinalIgnoreCase))
        {
            PrivateKeyBox.Text = File.Exists(defaultKey) ? defaultKey : "";
            PrivatePasswordBox.Text = "";
            ShowSelectedKeyHint();
        }
    }

    private void ShowSelectedKeyHint()
    {
        var path = PrivateKeyBox.Text;
        Control<TextBlock>("SelectedKeyText").Text = !string.IsNullOrWhiteSpace(path) && File.Exists(path)
            ? "Signing key file selected: " + path + Environment.NewLine +
              "Enter its passphrase on Signing key, then use Check key."
            : "Signing key: select an existing private key in Signing key.";
        Control<TextBlock>("KeyStatus").Text = !string.IsNullOrWhiteSpace(path) && File.Exists(path)
            ? "Existing private key selected. Enter its passphrase, then use Check key."
            : "Select a private key to check it or register its public half in the Mids source.";
    }

    private void ShowPackages(object? sender, RoutedEventArgs e) => ShowPage("Packages");
    private void ShowManifest(object? sender, RoutedEventArgs e) => ShowPage("Manifest");
    private void ShowInstallation(object? sender, RoutedEventArgs e) => ShowPage("Installation");
    private void ShowKey(object? sender, RoutedEventArgs e) => ShowPage("Key");

    private void ShowPage(string page)
    {
        foreach (var name in new[] { "Packages", "Manifest", "Installation", "Key" })
        {
            Control<StackPanel>(name + "Page").IsVisible = name == page;
            var classes = Control<Button>(name + "Nav").Classes;
            if (name == page && !classes.Contains("active")) classes.Add("active");
            if (name != page) classes.Remove("active");
        }
    }

    private async Task RefreshIdentityAsync()
    {
        try
        {
            _identity = await ReleasePackageBuilder.ReadIdentityAsync(RepositoryBox.Text ?? "", CancellationToken.None);
            Control<TextBlock>("SidebarVersion").Text = _identity.FileVersion + " · " + _identity.Tag;
            Control<TextBlock>("ApplicationVersion").Text = _identity.FileVersion + " · includes Updater.exe";
            var defaultOutput = Path.Combine(RepositoryBox.Text!, "artifacts", "release-files");
            if (OutputBox.Text == defaultOutput)
            {
                OutputBox.Text = Path.Combine(defaultOutput, _identity.Tag);
                PackageFolderBox.Text = OutputBox.Text;
                InstallationPackageFolderBox.Text = OutputBox.Text;
            }
            var defaultInstallationOutput = Path.Combine(RepositoryBox.Text!, "artifacts", "installation-files");
            if (InstallationOutputBox.Text == defaultInstallationOutput)
                InstallationOutputBox.Text = Path.Combine(defaultInstallationOutput, _identity.Tag);
            UpdateApplicationTag();
        }
        catch (Exception error)
        {
            _identity = null;
            Control<TextBlock>("SidebarVersion").Text = "Version unavailable";
            Control<TextBlock>("ApplicationVersion").Text = "Could not read Version.props";
            Control<TextBlock>("PackageStatus").Text = "Version check failed: " + error.Message;
        }
    }

    private async Task RefreshProvidersAsync()
    {
        await InspectProviderAsync(ProviderId.Homecoming, HomecomingCheck, "HomecomingVersion");
        await InspectProviderAsync(ProviderId.Rebirth, RebirthCheck, "RebirthVersion");
        await InspectProviderAsync(ProviderId.Thunderspy, ThunderSpyCheck, "ThunderSpyVersion");
    }

    private async Task InspectProviderAsync(ProviderId provider, CheckBox check, string label)
    {
        var name = ProviderStorageLayout.GetProviderFolderName(provider);
        var directory = Path.Combine(ProvidersBox.Text ?? "", name);
        var database = Path.Combine(directory, ProviderStorageLayout.GetPackageFileName(provider));
        try
        {
            var bundle = await new ProviderPackageReader().VerifyArchiveIntegrityAsync(database);
            if (bundle.Provider != provider || bundle.DevelopmentPackage ||
                bundle.SchemaVersion != ProviderManifest.CurrentSchemaVersion ||
                bundle.LocalDatabase.LocallyModified || bundle.LocalDatabase.IsCustom)
                throw new InvalidDataException("Not a current release bundle.");
            if (provider == ProviderId.Homecoming &&
                new[] { "Powers", "Powersets" }.Any(folder =>
                    !Directory.Exists(Path.Combine(directory, "Assets", folder)) ||
                    !Directory.EnumerateFiles(Path.Combine(directory, "Assets", folder), "*.png").Any()))
                throw new InvalidDataException("Companion images are missing.");
            check.IsEnabled = true;
            Control<TextBlock>(label).Text = bundle.PackageVersion + " · release bundle found";
        }
        catch (Exception)
        {
            check.IsChecked = false;
            check.IsEnabled = false;
            Control<TextBlock>(label).Text = "No validated release bundle available";
        }
    }

    private void ApplicationSelectionChanged(object? sender, RoutedEventArgs e)
    {
        if (_ready) UpdateApplicationTag();
    }

    private void UpdateApplicationTag()
    {
        var selected = ApplicationCheck.IsChecked == true;
        ReleaseTagBox.IsReadOnly = selected;
        if (selected && _identity is not null) ReleaseTagBox.Text = _identity.Tag;
    }

    private void ManifestHistoryChanged(object? sender, RoutedEventArgs e)
    {
        if (_ready) UpdateManifestHistory();
    }

    private void UpdateManifestHistory()
    {
        var enabled = Control<RadioButton>("ExistingManifestRadio").IsChecked == true;
        PreviousManifestBox.IsEnabled = enabled;
        Control<Button>("BrowsePreviousButton").IsEnabled = enabled;
    }

    private async void BrowseRepository(object? sender, RoutedEventArgs e)
    {
        var chosen = await PickFolderAsync("Select the Mids solution folder");
        if (chosen is null) return;
        var previousRepository = RepositoryBox.Text;
        RepositoryBox.Text = chosen;
        ProvidersBox.Text = Path.Combine(chosen, "ProviderDatabases");
        InstallationRepositoryBox.Text = chosen;
        InstallationProvidersBox.Text = ProvidersBox.Text;
        InstallationOutputBox.Text = Path.Combine(chosen, "artifacts", "installation-files");
        SelectRepositorySigningKey(chosen, previousRepository);
        await RefreshIdentityAsync();
        await RefreshProvidersAsync();
    }

    private async void BrowseProviders(object? sender, RoutedEventArgs e)
    {
        var chosen = await PickFolderAsync("Select release provider bundles");
        if (chosen is null) return;
        ProvidersBox.Text = chosen;
        await RefreshProvidersAsync();
    }

    private async void BrowseOutput(object? sender, RoutedEventArgs e)
    {
        var chosen = await PickFolderAsync("Select a new or empty output folder");
        if (chosen is null) return;
        OutputBox.Text = chosen;
        PackageFolderBox.Text = chosen;
        InstallationPackageFolderBox.Text = chosen;
    }

    private async void BrowsePackageFolder(object? sender, RoutedEventArgs e)
    {
        var chosen = await PickFolderAsync("Select the folder containing .mru packages");
        if (chosen is not null) PackageFolderBox.Text = chosen;
    }

    private void InstallationModeChanged(object? sender, RoutedEventArgs e)
    {
        if (!_ready) return;
        var development = DevelopmentInstallationRadio.IsChecked == true;
        Control<StackPanel>("ReleasePackageInputs").IsVisible = !development;
        Control<StackPanel>("DevelopmentProviderInputs").IsVisible = development;
        Control<TextBlock>("InstallationModeHint").Text = development
            ? "Build an isolated Debug installation to test the launcher and provider loading."
            : "The release files use the same application bytes as the selected .mru package.";
        Control<Button>("CreateInstallationButton").Content = development
            ? "Create development test installation" : "Create installer layout and ZIP";
        if (development && InstallationHomecomingCheck.IsChecked != true &&
            InstallationRebirthCheck.IsChecked != true && InstallationThunderSpyCheck.IsChecked != true)
            InstallationHomecomingCheck.IsChecked = true;
    }

    private async void BrowseInstallationRepository(object? sender, RoutedEventArgs e)
    {
        var chosen = await PickFolderAsync("Select the Mids solution folder");
        if (chosen is not null) InstallationRepositoryBox.Text = chosen;
    }

    private async void BrowseInstallationPackages(object? sender, RoutedEventArgs e)
    {
        var chosen = await PickFolderAsync("Select the folder containing release .mru packages");
        if (chosen is not null) InstallationPackageFolderBox.Text = chosen;
    }

    private async void BrowseInstallationProviders(object? sender, RoutedEventArgs e)
    {
        var chosen = await PickFolderAsync("Select development provider bundles");
        if (chosen is not null) InstallationProvidersBox.Text = chosen;
    }

    private async void BrowseInstallationOutput(object? sender, RoutedEventArgs e)
    {
        var chosen = await PickFolderAsync("Select a new or empty installation output folder");
        if (chosen is not null) InstallationOutputBox.Text = chosen;
    }

    private async void BrowsePreviousManifest(object? sender, RoutedEventArgs e)
    {
        var chosen = await PickFileAsync("Select the preceding signed manifest", "*.json");
        if (chosen is not null) PreviousManifestBox.Text = chosen;
    }

    private async void BrowsePrivateKey(object? sender, RoutedEventArgs e)
    {
        var chosen = await PickFileAsync("Select the update manifest private key", "*.pem");
        if (chosen is not null)
        {
            PrivateKeyBox.Text = chosen;
            PrivatePasswordBox.Text = "";
            ShowSelectedKeyHint();
        }
    }

    private async void BrowseNewPrivateKey(object? sender, RoutedEventArgs e)
    {
        var file = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = "Save a new encrypted update private key",
            SuggestedFileName = "mids-update-private.pem",
            DefaultExtension = "pem",
            FileTypeChoices = [new FilePickerFileType("PEM key") { Patterns = ["*.pem"] }]
        });
        var path = file?.TryGetLocalPath();
        if (path is not null) NewPrivateKeyBox.Text = path;
    }

    private async Task<string?> PickFolderAsync(string title)
    {
        var folders = await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions
        {
            Title = title, AllowMultiple = false
        });
        return folders.FirstOrDefault()?.TryGetLocalPath();
    }

    private async Task<string?> PickFileAsync(string title, string pattern)
    {
        var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = title, AllowMultiple = false,
            FileTypeFilter = [new FilePickerFileType("Files") { Patterns = [pattern] }]
        });
        return files.FirstOrDefault()?.TryGetLocalPath();
    }

    private async void CreatePackages(object? sender, RoutedEventArgs e)
    {
        var button = Control<Button>("CreatePackagesButton");
        var status = Control<TextBlock>("PackageStatus");
        button.IsEnabled = false;
        try
        {
            var providers = new List<ProviderId>();
            if (HomecomingCheck.IsChecked == true) providers.Add(ProviderId.Homecoming);
            if (RebirthCheck.IsChecked == true) providers.Add(ProviderId.Rebirth);
            if (ThunderSpyCheck.IsChecked == true) providers.Add(ProviderId.Thunderspy);
            var request = new PackageRequest(RepositoryBox.Text ?? "", OutputBox.Text ?? "",
                ProvidersBox.Text ?? "", ReleaseTagBox.Text?.Trim() ?? "",
                ApplicationCheck.IsChecked == true, providers);
            var files = await ReleasePackageBuilder.CreatePackagesAsync(request,
                new Progress<string>(message => status.Text = message), CancellationToken.None);
            PackageFolderBox.Text = OutputBox.Text;
            InstallationPackageFolderBox.Text = OutputBox.Text;
            Control<TextBlock>("PackageFiles").Text = string.Join(Environment.NewLine,
                files.Select(Path.GetFileName));
            status.Text = "Packages created and verified locally. Upload them manually before publishing the manifest.";
        }
        catch (Exception error) { status.Text = "Packaging failed: " + error.Message; }
        finally { button.IsEnabled = true; }
    }

    private async void CreateInstallation(object? sender, RoutedEventArgs e)
    {
        var button = Control<Button>("CreateInstallationButton");
        var status = Control<TextBlock>("InstallationStatus");
        button.IsEnabled = false;
        try
        {
            var providers = new List<ProviderId>();
            if (InstallationHomecomingCheck.IsChecked == true) providers.Add(ProviderId.Homecoming);
            if (InstallationRebirthCheck.IsChecked == true) providers.Add(ProviderId.Rebirth);
            if (InstallationThunderSpyCheck.IsChecked == true) providers.Add(ProviderId.Thunderspy);
            var request = new InstallationRequest(InstallationRepositoryBox.Text ?? "",
                InstallationPackageFolderBox.Text ?? "", InstallationProvidersBox.Text ?? "",
                InstallationOutputBox.Text ?? "", DevelopmentInstallationRadio.IsChecked == true, providers);
            var files = await ReleasePackageBuilder.CreateInstallationAsync(request,
                new Progress<string>(message => status.Text = message), CancellationToken.None);
            status.Text = "Created locally:" + Environment.NewLine + string.Join(Environment.NewLine, files);
        }
        catch (Exception error) { status.Text = "Installation preparation failed: " + error.Message; }
        finally { button.IsEnabled = true; }
    }

    private async void CreateManifest(object? sender, RoutedEventArgs e)
    {
        var button = Control<Button>("CreateManifestButton");
        var status = Control<TextBlock>("ManifestStatus");
        button.IsEnabled = false;
        try
        {
            var request = new ManifestRequest(PackageFolderBox.Text ?? "",
                DownloadBaseBox.Text ?? "", PreviousManifestBox.Text,
                PrivateKeyBox.Text ?? "", PrivatePasswordBox.Text,
                Control<RadioButton>("FirstManifestRadio").IsChecked == true);
            var file = await ReleasePackageBuilder.CreateManifestAsync(request,
                new Progress<string>(message => status.Text = message), CancellationToken.None);
            status.Text = "Created " + file + Environment.NewLine +
                          "After manually checking the public asset links, upload this manifest to updates.midsreborn.com/4.0/.";
        }
        catch (Exception error) { status.Text = "Manifest creation failed: " + error.Message; }
        finally { button.IsEnabled = true; }
    }

    private async void InspectKey(object? sender, RoutedEventArgs e)
    {
        var status = Control<TextBlock>("KeyStatus");
        try
        {
            var info = await ManifestKeyService.InspectAsync(PrivateKeyBox.Text ?? "",
                PrivatePasswordBox.Text ?? "", CancellationToken.None);
            status.Text = info.TrustedByCurrentBuild
                ? "Trusted by this build: " + info.KeyId
                : "This key is not trusted by this running build. Register its public half, rebuild Mids and Updater, then restart Packager. Key ID: " + info.KeyId;
            Control<TextBlock>("SelectedKeyText").Text = status.Text;
        }
        catch (Exception error) { status.Text = "Key check failed: " + error.Message; }
    }

    private async void RegisterKey(object? sender, RoutedEventArgs e)
    {
        var button = Control<Button>("RegisterKeyButton");
        var status = Control<TextBlock>("KeyStatus");
        button.IsEnabled = false;
        try
        {
            var keyId = await ManifestKeyService.RegisterExistingKeyAsync(
                RepositoryBox.Text ?? "", PrivateKeyBox.Text ?? "",
                PrivatePasswordBox.Text ?? "", CancellationToken.None);
            status.Text = "Public key registered in the shared Mids source: " + keyId +
                          Environment.NewLine + "Rebuild Mids and Updater, restart Packager, then use Check key. The private key remains local.";
            Control<TextBlock>("SelectedKeyText").Text = "Public key registered in source; rebuild and restart Packager before signing.";
        }
        catch (Exception error) { status.Text = "Public-key registration failed: " + error.Message; }
        finally { button.IsEnabled = true; }
    }

    private async void GenerateKey(object? sender, RoutedEventArgs e)
    {
        var button = Control<Button>("GenerateKeyButton");
        var status = Control<TextBlock>("GenerationStatus");
        var passphrase = NewPasswordBox.Text ?? "";
        if (passphrase != ConfirmPasswordBox.Text)
        {
            status.Text = "The passphrases do not match.";
            return;
        }
        button.IsEnabled = false;
        try
        {
            var info = await ManifestKeyService.GenerateAsync(RepositoryBox.Text ?? "",
                NewPrivateKeyBox.Text ?? "", passphrase, CancellationToken.None);
            PrivateKeyBox.Text = info.PrivateKeyPath;
            string registration;
            var registered = false;
            try
            {
                await ManifestKeyService.RegisterPublicKeyAsync(RepositoryBox.Text ?? "",
                    info.PublicKeyPath, info.KeyId, CancellationToken.None);
                registered = true;
                registration = "Public key registered in the shared Mids source. Rebuild Mids and Updater, restart Packager, then use Check key.";
            }
            catch (Exception error)
            {
                registration = "The key files were created, but public-key registration failed: " +
                               error.Message + Environment.NewLine +
                               "Use Register public key in Mids source to retry with this private key.";
            }
            PrivatePasswordBox.Text = "";
            NewPasswordBox.Text = "";
            ConfirmPasswordBox.Text = "";
            status.Text = "Encrypted private key: " + info.PrivateKeyPath + Environment.NewLine +
                          "Public key: " + info.PublicKeyPath + Environment.NewLine +
                          "Key ID: " + info.KeyId + Environment.NewLine +
                          registration + Environment.NewLine +
                          "Re-enter the passphrase above when ready to sign.";
            Control<TextBlock>("SelectedKeyText").Text = registered
                ? "New key registered in source; rebuild and restart Packager before signing."
                : "New key created, but its public key still needs registration before signing.";
        }
        catch (Exception error) { status.Text = "Key generation failed: " + error.Message; }
        finally { button.IsEnabled = true; }
    }
}
