using Mids_Reborn.Core.Base.Data_Classes;
using Mids_Reborn.Core.Base.Display;
using Mids_Reborn.Core.Base.Master_Classes;
using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;

namespace Mids_Reborn.Core
{
    public sealed class AssetSession : IDisposable
    {
        public const long DecodedImageBudgetBytes = 64L * 1024 * 1024;

        private readonly object _cacheGate = new();
        private readonly LinkedList<(string CacheKey, string OwnerKey, Dictionary<string, ExtendedBitmap> Owner, ExtendedBitmap Image, long Bytes)> _decodedLru = [];
        private readonly Dictionary<string, LinkedListNode<(string CacheKey, string OwnerKey, Dictionary<string, ExtendedBitmap> Owner, ExtendedBitmap Image, long Bytes)>> _decodedNodes = new(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, Dictionary<string, string>> _exactImagePathsByBucket = new(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, Dictionary<string, string>> _normalizedImagePathsByBucket = new(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, string> _resolvedImagePaths = new(StringComparer.OrdinalIgnoreCase);
        private int _disposed;

        public string ProviderRoot { get; internal set; } = string.Empty;
        internal IReadOnlyList<string> ProviderRoots { get; set; } = [];
        public IReadOnlyList<string> IndexedImagePaths => Images.Select(image => image.Path).ToArray();
        public bool IsLoaded { get; internal set; }
        public IReadOnlyList<ExtendedBitmap> LoadedButtons => Buttons.AsReadOnly();
        public IReadOnlyList<ExtendedBitmap> LoadedEnhancements => Enhancements.AsReadOnly();
        public IReadOnlyDictionary<Point, ExtendedBitmap> LoadedBorders =>
            new System.Collections.ObjectModel.ReadOnlyDictionary<Point, ExtendedBitmap>(Borders);
        public IReadOnlyDictionary<int, ExtendedBitmap> LoadedSets =>
            new System.Collections.ObjectModel.ReadOnlyDictionary<int, ExtendedBitmap>(Sets);
        public IReadOnlyDictionary<int, ExtendedBitmap> LoadedClasses =>
            new System.Collections.ObjectModel.ReadOnlyDictionary<int, ExtendedBitmap>(Classes);
        public IReadOnlyDictionary<int, ExtendedBitmap> LoadedArchetypes =>
            new System.Collections.ObjectModel.ReadOnlyDictionary<int, ExtendedBitmap>(Archetypes);
        public IReadOnlyDictionary<int, ExtendedBitmap> LoadedOrigins =>
            new System.Collections.ObjectModel.ReadOnlyDictionary<int, ExtendedBitmap>(Origins);
        public IReadOnlyDictionary<int, ExtendedBitmap> LoadedPowersets =>
            new System.Collections.ObjectModel.ReadOnlyDictionary<int, ExtendedBitmap>(Powersets);
        public long PinnedDecodedBytes { get; private set; }
        public long CachedDecodedBytes { get; private set; }
        public long TotalDecodedBytes => PinnedDecodedBytes + CachedDecodedBytes;
        public int CachedDecodedImageCount { get { lock (_cacheGate) return _decodedNodes.Count; } }

        internal List<AssetManager.ImageInfo> Images { get; set; } = [];
        internal bool Initialized { get; set; }
        internal List<ExtendedBitmap> Buttons { get; } = [];
        internal List<ExtendedBitmap> Enhancements { get; } = [];
        internal Dictionary<IEnhancement, int> EnhancementImageIndexes { get; } = new(ReferenceEqualityComparer.Instance);
        internal Dictionary<EnhancementSet, int> EnhancementSetImageIndexes { get; } = new(ReferenceEqualityComparer.Instance);
        internal Dictionary<Point, ExtendedBitmap> Borders { get; } = [];
        internal Dictionary<int, ExtendedBitmap> Sets { get; } = [];
        internal Dictionary<int, ExtendedBitmap> Classes { get; } = [];
        internal Dictionary<int, ExtendedBitmap> SetTypes { get; } = [];
        internal Dictionary<int, ExtendedBitmap> EnhTypes { get; } = [];
        internal Dictionary<int, ExtendedBitmap> EnhGrades { get; } = [];
        internal Dictionary<int, ExtendedBitmap> EnhSpecials { get; } = [];
        internal Dictionary<int, ExtendedBitmap> Archetypes { get; } = [];
        internal Dictionary<int, ExtendedBitmap> Origins { get; } = [];
        internal Dictionary<int, ExtendedBitmap> Powersets { get; } = [];
        internal Dictionary<string, ExtendedBitmap> NamedPowerImages { get; } = new(StringComparer.OrdinalIgnoreCase);
        internal Dictionary<string, ExtendedBitmap> NamedEnhancementImages { get; } = new(StringComparer.OrdinalIgnoreCase);
        internal Dictionary<string, ExtendedBitmap> NamedOverlayImages { get; } = new(StringComparer.OrdinalIgnoreCase);
        internal Dictionary<string, ExtendedBitmap> NamedAlignmentImages { get; } = new(StringComparer.OrdinalIgnoreCase);
        internal ExtendedBitmap UnknownIcon { get; set; } = null!;
        internal ExtendedBitmap EmptySlot { get; set; } = null!;
        internal ExtendedBitmap NewSlot { get; set; } = null!;
        internal ExtendedBitmap RecipeIcon { get; set; } = null!;
        internal ExtendedBitmap RecipeIconTransparent { get; set; } = null!;
        internal int OriginIndex { get; set; }

        internal void RebuildImagePathIndexes()
        {
            lock (_cacheGate)
            {
                _exactImagePathsByBucket.Clear();
                _normalizedImagePathsByBucket.Clear();
                _resolvedImagePaths.Clear();

                foreach (var image in Images.OrderBy(item => item.IsBase ? 1 : 0))
                {
                    if (string.IsNullOrWhiteSpace(image.Bucket) ||
                        string.IsNullOrWhiteSpace(image.FileName) ||
                        string.IsNullOrWhiteSpace(image.Path))
                    {
                        continue;
                    }

                    if (!_exactImagePathsByBucket.TryGetValue(image.Bucket, out var exact))
                    {
                        exact = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                        _exactImagePathsByBucket[image.Bucket] = exact;
                    }

                    if (!_normalizedImagePathsByBucket.TryGetValue(image.Bucket, out var normalized))
                    {
                        normalized = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                        _normalizedImagePathsByBucket[image.Bucket] = normalized;
                    }

                    exact.TryAdd(image.FileName, image.Path);
                    var normalizedName = AssetManager.NormalizeImageNameKey(image.FileName);
                    if (!string.IsNullOrWhiteSpace(normalizedName))
                    {
                        normalized.TryAdd(normalizedName, image.Path);
                    }
                }
            }
        }

        internal bool TryResolveIndexedImagePath(
            string cacheName,
            string bucket,
            string imageName,
            IEnumerable<string> candidates,
            out string path)
        {
            var resolutionKey = $"{cacheName}:{imageName}";
            lock (_cacheGate)
            {
                if (_resolvedImagePaths.TryGetValue(resolutionKey, out path))
                {
                    return path.Length > 0;
                }

                if (_exactImagePathsByBucket.TryGetValue(bucket, out var exact) &&
                    _normalizedImagePathsByBucket.TryGetValue(bucket, out var normalized))
                {
                    foreach (var candidate in candidates
                                 .Where(value => !string.IsNullOrWhiteSpace(value))
                                 .Distinct(StringComparer.OrdinalIgnoreCase))
                    {
                        if (exact.TryGetValue(candidate, out path))
                        {
                            _resolvedImagePaths[resolutionKey] = path;
                            return true;
                        }

                        var normalizedCandidate = AssetManager.NormalizeImageNameKey(candidate);
                        if (!string.IsNullOrWhiteSpace(normalizedCandidate) &&
                            normalized.TryGetValue(normalizedCandidate, out path))
                        {
                            _resolvedImagePaths[resolutionKey] = path;
                            return true;
                        }
                    }
                }

                path = string.Empty;
                _resolvedImagePaths[resolutionKey] = path;
                return false;
            }
        }

        internal void SealPinnedImages()
        {
            var pinned = Buttons
                .Concat(Enhancements)
                .Concat(Borders.Values)
                .Concat(Sets.Values)
                .Concat(Classes.Values)
                .Concat(SetTypes.Values)
                .Concat(EnhTypes.Values)
                .Concat(EnhGrades.Values)
                .Concat(EnhSpecials.Values)
                .Concat(Archetypes.Values)
                .Concat(Origins.Values)
                .Concat(Powersets.Values)
                .Concat(new[] { UnknownIcon, RecipeIcon, RecipeIconTransparent, EmptySlot, NewSlot });
            var unique = new HashSet<ExtendedBitmap>(ReferenceEqualityComparer.Instance);
            PinnedDecodedBytes = pinned
                .Where(image => image?.Bitmap != null && unique.Add(image))
                .Sum(image => EstimateDecodedBytes(image));
        }

        internal bool TryGetOrLoadNamed(
            string cacheName,
            Dictionary<string, ExtendedBitmap> owner,
            string imagePath,
            [NotNullWhen(true)] out ExtendedBitmap? image)
        {
            var cacheKey = $"{cacheName}:{Path.GetFullPath(imagePath)}";
            lock (_cacheGate)
            {
                if (_decodedNodes.TryGetValue(cacheKey, out var cached))
                {
                    _decodedLru.Remove(cached);
                    _decodedLru.AddLast(cached);
                    image = cached.Value.Image;
                    return image.Bitmap != null;
                }

                ExtendedBitmap loaded;
                try
                {
                    loaded = new ExtendedBitmap(imagePath);
                }
                catch (Exception exception) when (exception is ArgumentException or IOException or OutOfMemoryException)
                {
                    image = null;
                    return false;
                }

                var bytes = EstimateDecodedBytes(loaded);
                if (loaded.Bitmap == null || bytes <= 0 || bytes > DecodedImageBudgetBytes ||
                    PinnedDecodedBytes + bytes > DecodedImageBudgetBytes)
                {
                    loaded.Dispose();
                    image = null;
                    return false;
                }

                while (PinnedDecodedBytes + CachedDecodedBytes + bytes > DecodedImageBudgetBytes &&
                       _decodedLru.First != null)
                {
                    Evict(_decodedLru.First);
                }

                owner[imagePath] = loaded;
                var node = _decodedLru.AddLast((cacheKey, imagePath, owner, loaded, bytes));
                _decodedNodes[cacheKey] = node;
                CachedDecodedBytes += bytes;
                image = loaded;
                return true;
            }
        }

        private void Evict(LinkedListNode<(string CacheKey, string OwnerKey, Dictionary<string, ExtendedBitmap> Owner, ExtendedBitmap Image, long Bytes)> node)
        {
            _decodedLru.Remove(node);
            _decodedNodes.Remove(node.Value.CacheKey);
            node.Value.Owner.Remove(node.Value.OwnerKey);
            CachedDecodedBytes -= node.Value.Bytes;
            node.Value.Image.Dispose();
        }

        internal void RemoveDecodedImagesUnder(string root)
        {
            var prefix = Path.GetFullPath(root).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
            lock (_cacheGate)
            {
                foreach (var node in _decodedNodes.Values
                             .Where(node => Path.GetFullPath(node.Value.OwnerKey).StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                             .ToArray())
                    Evict(node);
            }
        }

        private static long EstimateDecodedBytes(ExtendedBitmap image)
        {
            var bitmap = image.Bitmap;
            return bitmap == null ? 0 : checked((long)bitmap.Width * bitmap.Height * 4L);
        }

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _disposed, 1) != 0) return;
            ExtendedBitmap[] decoded;
            lock (_cacheGate)
            {
                decoded = _decodedLru.Select(node => node.Image).ToArray();
            }
            var images = Buttons
                .Concat(Enhancements)
                .Concat(Borders.Values)
                .Concat(Sets.Values)
                .Concat(Classes.Values)
                .Concat(SetTypes.Values)
                .Concat(EnhTypes.Values)
                .Concat(EnhGrades.Values)
                .Concat(EnhSpecials.Values)
                .Concat(Archetypes.Values)
                .Concat(Origins.Values)
                .Concat(Powersets.Values)
                .Concat(NamedPowerImages.Values)
                .Concat(NamedEnhancementImages.Values)
                .Concat(NamedOverlayImages.Values)
                .Concat(NamedAlignmentImages.Values)
                .Concat(decoded)
                .Concat(new[] { UnknownIcon, RecipeIcon, RecipeIconTransparent, EmptySlot, NewSlot });
            var disposed = new HashSet<ExtendedBitmap>(ReferenceEqualityComparer.Instance);
            foreach (var image in images.Where(image => image != null))
            {
                if (disposed.Add(image)) image.Dispose();
            }

            Buttons.Clear(); Enhancements.Clear(); EnhancementImageIndexes.Clear();
            EnhancementSetImageIndexes.Clear(); Borders.Clear(); Sets.Clear(); Classes.Clear();
            SetTypes.Clear(); EnhTypes.Clear(); EnhGrades.Clear(); EnhSpecials.Clear();
            Archetypes.Clear(); Origins.Clear(); Powersets.Clear(); NamedPowerImages.Clear();
            NamedEnhancementImages.Clear(); NamedOverlayImages.Clear(); NamedAlignmentImages.Clear();
            lock (_cacheGate)
            {
                _decodedLru.Clear();
                _decodedNodes.Clear();
                _exactImagePathsByBucket.Clear();
                _normalizedImagePathsByBucket.Clear();
                _resolvedImagePaths.Clear();
                CachedDecodedBytes = 0;
            }
            PinnedDecodedBytes = 0;
            IsLoaded = false;
        }
    }

    /// <summary>
    /// A static manager for loading and retrieving game image assets.
    /// It uses ExtendedBitmap to ensure proper resource management.
    /// IMPORTANT: Call the Shutdown() method when the application is closing to prevent memory leaks.
    /// </summary>
    public static class AssetManager
    {
        private enum BorderState
        {
            Training = 0,
            DualOrigin = 1,
            SingleOrigin = 2,
            Special = 3,
            Invention = 4,
            SetCrafted = 5,
            SetAttuned = 6,
            SetSuperiorAttuned = 7
        }

        private const int IconLarge = 64;
        private const int IconSmall = 32;
        private const string ImageFilter = "*.png";
        private const string BucketArchetypes = "archetypes";
        private const string BucketClasses = "classes";
        private const string BucketEnhancements = "enhancements";
        private const string BucketOrigins = "origins";
        private const string BucketOverlay = "overlay";
        private const string BucketPowers = "powers";
        private const string BucketPowersets = "powersets";
        private const string BucketSets = "sets";
        private const string BucketTypesRoot = "types";
        private const string BucketTypeGrades = "types/grades";
        private const string BucketTypeSets = "types/sets";

        private static readonly AsyncLocal<AssetSession?> PreparingSession = new();
        private static AssetSession _activeSession = new();
        private static AssetSession Session => PreparingSession.Value ?? Volatile.Read(ref _activeSession);
        private static List<ImageInfo> Images { get => Session.Images; set => Session.Images = value; }
        private static bool Initialized { get => Session.Initialized; set => Session.Initialized = value; }
        private static string ProviderAssetRoot { get => Session.ProviderRoot; set => Session.ProviderRoot = value; }

        #region Image Collections (Using ExtendedBitmap)
        public static List<ExtendedBitmap> Buttons => Session.Buttons;
        public static List<ExtendedBitmap> Enhancements => Session.Enhancements;
        public static Dictionary<Point, ExtendedBitmap> Borders => Session.Borders;
        public static Dictionary<int, ExtendedBitmap> Sets => Session.Sets;
        public static Dictionary<int, ExtendedBitmap> Classes => Session.Classes;
        public static Dictionary<int, ExtendedBitmap> SetTypes => Session.SetTypes;
        public static Dictionary<int, ExtendedBitmap> EnhTypes => Session.EnhTypes;
        public static Dictionary<int, ExtendedBitmap> EnhGrades => Session.EnhGrades;
        public static Dictionary<int, ExtendedBitmap> EnhSpecials => Session.EnhSpecials;
        public static Dictionary<int, ExtendedBitmap> Archetypes => Session.Archetypes;
        public static Dictionary<int, ExtendedBitmap> Origins => Session.Origins;
        public static Dictionary<int, ExtendedBitmap> Powersets => Session.Powersets;
        private static Dictionary<string, ExtendedBitmap> NamedPowerImages => Session.NamedPowerImages;
        private static Dictionary<string, ExtendedBitmap> NamedEnhancementImages => Session.NamedEnhancementImages;
        private static Dictionary<string, ExtendedBitmap> NamedOverlayImages => Session.NamedOverlayImages;
        private static Dictionary<string, ExtendedBitmap> NamedAlignmentImages => Session.NamedAlignmentImages;
        public static ExtendedBitmap UnknownIcon { get => Session.UnknownIcon; private set => Session.UnknownIcon = value; }
        public static ExtendedBitmap EmptySlot { get => Session.EmptySlot; private set => Session.EmptySlot = value; }
        public static ExtendedBitmap NewSlot { get => Session.NewSlot; private set => Session.NewSlot = value; }
        public static ExtendedBitmap RecipeIcon { get => Session.RecipeIcon; private set => Session.RecipeIcon = value; }
        public static ExtendedBitmap RecipeIconTransparent { get => Session.RecipeIconTransparent; private set => Session.RecipeIconTransparent = value; }
        #endregion

        public static int OriginIndex { get => Session.OriginIndex; set => Session.OriginIndex = value; }

        public static AssetSession CurrentSession => Volatile.Read(ref _activeSession);

        internal static int GetEnhancementImageIndex(IEnhancement enhancement, int fallback) =>
            Session.EnhancementImageIndexes.TryGetValue(enhancement, out var index) ? index : fallback;

        internal static int GetEnhancementSetImageIndex(EnhancementSet set, int fallback) =>
            Session.EnhancementSetImageIndexes.TryGetValue(set, out var index) ? index : fallback;

        public static Task<AssetSession> PrepareSessionAsync(string path, CancellationToken cancellationToken = default)
        {
            return PrepareSessionAsync([path], cancellationToken);
        }

        public static Task<AssetSession> PrepareSessionAsync(
            IReadOnlyList<string> paths,
            CancellationToken cancellationToken = default)
        {
            return Task.Run(() =>
            {
                cancellationToken.ThrowIfCancellationRequested();
                var candidate = new AssetSession();
                PreparingSession.Value = candidate;
                try
                {
                    Initialize(paths);
                    LoadImages();
                    candidate.SealPinnedImages();
                    candidate.IsLoaded = true;
                    return candidate;
                }
                catch
                {
                    candidate.Dispose();
                    throw;
                }
                finally
                {
                    PreparingSession.Value = null;
                }
            }, cancellationToken);
        }

        public static AssetSession ActivateSession(AssetSession candidate)
        {
            ArgumentNullException.ThrowIfNull(candidate);
            if (!candidate.IsLoaded) throw new InvalidOperationException("The candidate asset session is not loaded.");
            return Interlocked.Exchange(ref _activeSession, candidate);
        }

        public static async Task ReplaceSessionAsync(string path, CancellationToken cancellationToken = default)
        {
            await ReplaceSessionAsync([path], cancellationToken).ConfigureAwait(false);
        }

        public static async Task ReplaceSessionAsync(
            IReadOnlyList<string> paths,
            CancellationToken cancellationToken = default)
        {
            var candidate = await PrepareSessionAsync(paths, cancellationToken).ConfigureAwait(false);
            var previous = ActivateSession(candidate);
            previous.Dispose();
        }

        /// <summary>
        /// Gathers all image paths but does not load them into memory.
        /// </summary>
        public static void Initialize(string path)
        {
            Initialize([path]);
        }

        public static void Initialize(IReadOnlyList<string> paths)
        {
            var roots = paths
                .Where(path => !string.IsNullOrWhiteSpace(path))
                .Select(Path.GetFullPath)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToArray();
            Session.ProviderRoots = roots;
            ProviderAssetRoot = roots.FirstOrDefault() ?? string.Empty;
            var baseImages = GetBaseImages();
            var extendedImages = roots.SelectMany(GetExtendedImages);
            Images = baseImages.Concat(extendedImages).ToList();
            Session.RebuildImagePathIndexes();
            Initialized = true;
        }

        public static void IndexOverlayImage(string assetsRoot, string imagePath)
        {
            var root = Path.GetFullPath(assetsRoot);
            var path = Path.GetFullPath(imagePath);
            var prefix = root.TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
            if (!path.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) || !File.Exists(path))
                throw new InvalidDataException($"Asset '{imagePath}' is outside the active editor overlay.");
            var relativePath = Path.GetRelativePath(root, path);
            var relativeDirectory = Path.GetDirectoryName(relativePath) ?? string.Empty;
            Images.RemoveAll(image => image.Path.Equals(path, StringComparison.OrdinalIgnoreCase));
            Images.Insert(0, new ImageInfo
            {
                FileName = Path.GetFileName(path),
                RelativeDirectory = relativeDirectory,
                Bucket = ClassifyImageBucket(relativeDirectory),
                Path = path,
                IsBase = false
            });
            Session.RebuildImagePathIndexes();
        }

        public static void RemoveOverlayRoot(string assetsRoot)
        {
            var root = Path.GetFullPath(assetsRoot);
            var prefix = root.TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
            Session.RemoveDecodedImagesUnder(root);
            Images.RemoveAll(image => Path.GetFullPath(image.Path).StartsWith(prefix, StringComparison.OrdinalIgnoreCase));
            Session.RebuildImagePathIndexes();
        }

        public static bool TryResolveImageFileName(IEnumerable<string> candidates, out string fileName)
        {
            fileName = string.Empty;
            if (!Initialized)
            {
                return false;
            }

            if (!TryFindImagePath(Images, candidates, out var path))
            {
                return false;
            }

            fileName = Path.GetFileName(path);
            return !string.IsNullOrWhiteSpace(fileName);
        }

        /// <summary>
        /// Loads all images into memory. Should be called after Initialize().
        /// To run asynchronously and not block the UI, call this method with Task.Run(() => AssetManager.LoadImages());
        /// </summary>
        public static void LoadImages()
        {
            if (!Initialized)
            {
                // Throw an exception to signal a critical error to the calling code.
                throw new InvalidOperationException("Attempted to access image assets before initialization.");
            }

            // Group images by directory for faster lookups
            var imageGroups = BuildImageGroups();
            var baseImages = Images.Where(x => x.IsBase).ToList();

            // Load common base images
            EmptySlot = new ExtendedBitmap(
                TryFindImagePath(imageGroups[BucketTypesRoot], ["None.png"], out var emptySlotPath)
                    ? emptySlotPath
                    : string.Empty);
            NewSlot = new ExtendedBitmap(
                TryFindImagePath(Images, ["Newslot.png"], out var newSlotPath)
                    ? newSlotPath
                    : string.Empty);

            // Load recipe images
            RecipeIcon = new ExtendedBitmap(
                TryFindImagePath(Images, ["Recipe.png"], out var recipePath)
                    ? recipePath
                    : string.Empty);
            RecipeIconTransparent = new ExtendedBitmap(
                TryFindImagePath(Images, ["Recipe2.png"], out var recipeTransparentPath)
                    ? recipeTransparentPath
                    : string.Empty);

            var unknownPath = TryFindImagePath(Images, ["Unknown.png"], out var resolvedUnknownPath)
                ? resolvedUnknownPath
                : string.Empty;
            UnknownIcon = new ExtendedBitmap(unknownPath);

            // Load button images
            var buttonPaths = Images.Where(x => x.IsBase && x.FileName.Contains("pSlot")).Select(x => x.Path).ToList();
            foreach (var path in buttonPaths)
            {
                Buttons.Add(new ExtendedBitmap(path));
            }

            // Load all other image categories
            LoadOriginImages(imageGroups[BucketOrigins]);
            LoadArchetypeImages(imageGroups[BucketArchetypes], baseImages);
            LoadPowersetImages(imageGroups[BucketPowersets], baseImages);
            LoadEnhancementImages(imageGroups[BucketEnhancements], baseImages);
            LoadEnhancementSetImages(imageGroups[BucketSets], imageGroups[BucketEnhancements], baseImages);
            LoadBorderImages(imageGroups[BucketOverlay]);
            LoadSetTypeImages(imageGroups[BucketTypeSets], baseImages);
            LoadEnhTypeImages(imageGroups[BucketTypeGrades], imageGroups[BucketTypesRoot], baseImages);
            LoadSpecialRailImages(imageGroups[BucketTypeSets], baseImages);
            LoadEnhancementClassImages(imageGroups[BucketClasses], imageGroups[BucketOverlay]);
        }

        public static void ReloadImages()
        {
            if (!Initialized)
            {
                return;
            }
            ReplaceSessionAsync(Session.ProviderRoots).GetAwaiter().GetResult();
        }

        public static void RefreshPowersetImages()
        {
            if (!Initialized)
            {
                throw new InvalidOperationException("Attempted to access image assets before initialization.");
            }

            var retired = new HashSet<ExtendedBitmap>(
                Powersets.Values.Where(image => image != null),
                ReferenceEqualityComparer.Instance).ToArray();
            Powersets.Clear();

            var imageGroups = BuildImageGroups();
            var baseImages = Images.Where(x => x.IsBase).ToList();
            LoadPowersetImages(imageGroups[BucketPowersets], baseImages);
            foreach (var image in retired)
            {
                image.Dispose();
            }
            Session.SealPinnedImages();
        }

        /// <summary>
        /// Disposes all loaded image assets to free up memory. Call this on application exit.
        /// </summary>
        public static void Shutdown()
        {
            Session.Dispose();
        }

        #region Loading Methods
        private static void LoadArchetypeImages(IEnumerable<ImageInfo> images, IEnumerable<ImageInfo> baseImages)
        {
            var unknownPath = baseImages.FirstOrDefault(i => i.FileName == "Unknown.png").Path;
            Archetypes.Clear();
            var classes = DatabaseAPI.Database.Classes;
            for (var index = 0; index < classes.Length; index++)
            {
                var className = classes[index].ClassName;
                var path = TryFindImagePath(images, BuildArchetypeImageCandidates(className), out var resolvedPath)
                    ? resolvedPath
                    : unknownPath;
                using var original = new ExtendedBitmap(path);
                Archetypes[index] = ResizeTo(original, IconSmall);
            }
        }

        private static void LoadPowersetImages(IEnumerable<ImageInfo> images, IEnumerable<ImageInfo> baseImages)
        {
            var unknownPath = baseImages.FirstOrDefault(i => i.FileName == "Unknown.png").Path;
            Powersets.Clear();
            var resizedByPath = new Dictionary<string, ExtendedBitmap>(StringComparer.OrdinalIgnoreCase);
            var powersets = DatabaseAPI.Database.Powersets;
            for (var index = 0; index < powersets.Length; index++)
            {
                var ps = powersets[index];
                var path = TryFindImagePath(images, BuildPowersetImageCandidates(ps.ImageName), out var resolvedPath)
                    ? resolvedPath
                    : unknownPath;
                Powersets[index] = GetOrCreateResized(resizedByPath, path, IconSmall);
            }
        }

        private static void LoadOriginImages(IEnumerable<ImageInfo> images)
        {
            Origins.Clear();
            for (int index = 0; index < DatabaseAPI.Database.Origins.Count; index++)
            {
                var origin = DatabaseAPI.Database.Origins[index];
                var path = TryFindImagePath(images, BuildOriginImageCandidates(origin.Name), out var resolvedPath)
                    ? resolvedPath
                    : string.Empty;
                if (string.IsNullOrWhiteSpace(path)) continue;
                using var original = new ExtendedBitmap(path);
                Origins[index] = ResizeTo(original, IconSmall);
            }
        }

        private static void LoadEnhancementClassImages(IEnumerable<ImageInfo> images, IEnumerable<ImageInfo> overlayImages)
        {
            var classImagePath = TryFindImagePath(overlayImages, ["uber.png"], out var resolvedClassOverlayPath)
                ? resolvedClassOverlayPath
                : string.Empty;
            var incImagePath = TryFindImagePath(overlayImages, ["Inc.png"], out var resolvedIncOverlayPath)
                ? resolvedIncOverlayPath
                : string.Empty;
            Classes.Clear();

            for (int index = 0; index < DatabaseAPI.Database.EnhancementClasses.Length; index++)
            {
                var classId = DatabaseAPI.Database.EnhancementClasses[index].ID;
                var iconPath = images.FirstOrDefault(i => i.FileName == $"{classId}.png").Path;
                if (string.IsNullOrWhiteSpace(iconPath)) continue;

                string overlayPath = (index >= 27 ? incImagePath : classImagePath);
                if (string.IsNullOrWhiteSpace(overlayPath)) continue;

                var finalImage = new ExtendedBitmap(IconLarge, IconLarge);
                using (var g = finalImage.Graphics)
                {
                    if (g == null)
                    {
                        finalImage.Dispose();
                        continue;
                    }

                    ConfigureGraphics(g);
                    using var overlayBitmap = new ExtendedBitmap(overlayPath);
                    using var resizedOverlay = ResizeTo(overlayBitmap, IconLarge);
                    if (resizedOverlay.Bitmap != null) g.DrawImage(resizedOverlay.Bitmap, 0, 0);

                    using var originalBitmap = new ExtendedBitmap(iconPath);
                    using var resizedIcon = ResizeTo(originalBitmap, IconLarge);
                    if (resizedIcon.Bitmap != null) g.DrawImage(resizedIcon.Bitmap, 0, 0);
                }
                Classes[index] = finalImage;
            }
        }

        private static void LoadEnhancementImages(IEnumerable<ImageInfo> images, IEnumerable<ImageInfo> baseImages)
        {
            var unknownPath = baseImages.FirstOrDefault(i => i.FileName == "Unknown.png").Path;
            Enhancements.Clear();
            Session.EnhancementImageIndexes.Clear();
            var preferredImages = new ImagePathLookup(images);
            var resizedByPath = new Dictionary<string, ExtendedBitmap>(StringComparer.OrdinalIgnoreCase);

            var enhancements = DatabaseAPI.Database.Enhancements;
            for (int index = 0; index < enhancements.Length; index++)
            {
                var enh = enhancements[index];
                if (!string.IsNullOrWhiteSpace(enh.Image))
                {
                    var path = TryFindImagePath(preferredImages, BuildNamedImageCandidates(enh.Image), out var resolvedPath)
                        ? resolvedPath
                        : unknownPath;
                    Enhancements.Add(GetOrCreateResized(resizedByPath, path, IconLarge));
                    Session.EnhancementImageIndexes[enh] = Enhancements.Count - 1;
                }
                else
                {
                    Enhancements.Add(new ExtendedBitmap(IconLarge, IconLarge));
                    Session.EnhancementImageIndexes[enh] = -1;
                }
            }
        }

        private static void LoadEnhancementSetImages(IEnumerable<ImageInfo> setImages, IEnumerable<ImageInfo> enhancementImages, IEnumerable<ImageInfo> baseImages)
        {
            var unknownPath = baseImages.FirstOrDefault(i => i.FileName == "Unknown.png").Path;
            Sets.Clear();
            Session.EnhancementSetImageIndexes.Clear();
            var preferredImages = new ImagePathLookup(setImages.Concat(enhancementImages));
            var resizedByPath = new Dictionary<string, ExtendedBitmap>(StringComparer.OrdinalIgnoreCase);
            var enhancementSets = DatabaseAPI.Database.EnhancementSets;
            for (int index = 0; index < enhancementSets.Count; index++)
            {
                var enhSet = enhancementSets[index];
                var path = TryFindImagePath(preferredImages, BuildNamedImageCandidates(enhSet.Image), out var resolvedPath)
                    ? resolvedPath
                    : unknownPath;
                Sets[index] = GetOrCreateResized(resizedByPath, path, IconLarge);
                Session.EnhancementSetImageIndexes[enhSet] = index;
            }
        }

        private static void LoadSetTypeImages(IEnumerable<ImageInfo> images, IEnumerable<ImageInfo> baseImages)
        {
            var unknownPath = baseImages.FirstOrDefault(i => i.FileName == "Unknown.png").Path;
            SetTypes.Clear();
            var setTypes = DatabaseAPI.Database.SetTypes;
            for (int index = 0; index < setTypes.Count; index++)
            {
                var shortName = setTypes[index].ShortName;
                var path = TryFindImagePath(images, BuildSetTypeImageCandidates(shortName), out var resolvedPath)
                    ? resolvedPath
                    : unknownPath;
                using var original = new ExtendedBitmap(path);
                SetTypes[index] = ResizeTo(original, IconLarge);
            }
        }

        private static void LoadEnhTypeImages(IEnumerable<ImageInfo> gradeImages, IEnumerable<ImageInfo> typeRootImages, IEnumerable<ImageInfo> baseImages)
        {
            var unknownPath = baseImages.FirstOrDefault(i => i.FileName == "Unknown.png").Path;
            EnhTypes.Clear();
            EnhGrades.Clear();

            var typeNames = Enum.GetNames(typeof(Enums.eType));
            for (int index = 0; index < typeNames.Length; index++)
            {
                var type = (Enums.eType)index;
                var candidateImages = type == Enums.eType.None ? typeRootImages : gradeImages;
                var path = TryFindImagePath(candidateImages, BuildEnhancementTypeImageCandidates(type), out var resolvedPath)
                    ? resolvedPath
                    : unknownPath;
                using var original = new ExtendedBitmap(path);
                EnhTypes[index] = ResizeTo(original, IconLarge);
            }

            var gradeNames = Enum.GetNames(typeof(Enums.eEnhGrade));
            for (int index = 0; index < gradeNames.Length; index++)
            {
                var grade = (Enums.eEnhGrade)index;
                var candidateImages = grade == Enums.eEnhGrade.None ? typeRootImages : gradeImages;
                var path = TryFindImagePath(candidateImages, BuildEnhancementGradeImageCandidates(grade), out var resolvedPath)
                    ? resolvedPath
                    : unknownPath;
                using var original = new ExtendedBitmap(path);
                EnhGrades[index] = ResizeTo(original, IconLarge);
            }
        }

        private static void LoadSpecialRailImages(IEnumerable<ImageInfo> images, IEnumerable<ImageInfo> baseImages)
        {
            var unknownPath = baseImages.FirstOrDefault(i => i.FileName == "Unknown.png").Path;
            EnhSpecials.Clear();

            var specialEnhancements = DatabaseAPI.Database.SpecialEnhancements;
            for (int index = 0; index < specialEnhancements.Count; index++)
            {
                var specialEnhancement = specialEnhancements[index];
                var path = TryFindImagePath(images, BuildSpecialRailImageCandidates(specialEnhancement), out var resolvedPath)
                    ? resolvedPath
                    : unknownPath;
                using var original = new ExtendedBitmap(path);
                EnhSpecials[index] = ResizeTo(original, IconLarge);
            }
        }

        private static void LoadBorderImages(IEnumerable<ImageInfo> images)
        {
            Borders.Clear();
            var origins = DatabaseAPI.Database.Origins;
            for (int originIndex = 0; originIndex < origins.Count; originIndex++)
            {
                foreach (BorderState borderState in Enum.GetValues(typeof(BorderState)))
                {
                    var path = TryFindImagePath(images, BuildBorderImageCandidates(origins[originIndex], borderState), out var resolvedPath)
                        ? resolvedPath
                        : string.Empty;
                    if (string.IsNullOrWhiteSpace(path)) continue;
                    using var original = new ExtendedBitmap(path);
                    Borders[new Point(originIndex, (int)borderState)] = ResizeTo(original, IconLarge);
                }
            }
        }
        #endregion

        #region Drawing Methods
        public static void DrawFlippingEnhancement(Graphics iTarget, Rectangle iDest, float iSize, int iImageIndex, Origin.Grade iGrade)
        {
            var iDest1 = iDest;
            iDest1.Width = (int)(iDest1.Width * iSize);
            iDest1.X += (iDest.Width - iDest1.Width) / 2;
            DrawEnhancementAt(iTarget, iDest1, iImageIndex, iGrade);
        }

        public static void DrawEnhancementAt(Graphics iTarget, Rectangle iDest, int iImageIndex, Origin.Grade iGrade)
        {
            if (iImageIndex < 0 || iImageIndex >= Enhancements.Count) return;
            var image = Enhancements[iImageIndex]?.Bitmap;
            if (image is null) return;

            ConfigureGraphics(iTarget);
            if (TryGetBorderBitmap(OriginIndex, GetBorderState(iGrade), out var borderImage) && borderImage?.Bitmap is not null)
            {
                iTarget.DrawImage(borderImage.Bitmap, iDest);
            }
            iTarget.DrawImage(image, iDest);
        }

        /// <summary>
        /// Draws an enhancement from its provider-aware named asset rather than trusting a
        /// session-local numeric image index. Database editor copies and newly added local
        /// enhancements can legitimately have no bound index yet.
        /// </summary>
        public static bool TryDrawNamedEnhancementAt(
            Graphics target,
            Rectangle destination,
            IEnhancement enhancement,
            Enums.eEnhGrade grade = Enums.eEnhGrade.None)
        {
            ArgumentNullException.ThrowIfNull(target);
            ArgumentNullException.ThrowIfNull(enhancement);

            var hasNamedImage = TryGetNamedEnhancementBitmap(enhancement.Image, out var enhancementImage) &&
                                enhancementImage?.Bitmap is not null;
            if (!hasNamedImage)
            {
                enhancementImage = UnknownIcon;
            }

            if (enhancementImage?.Bitmap is null)
            {
                return false;
            }

            ConfigureGraphics(target);
            if (TryGetBorderBitmap(enhancement, grade, out var borderImage) && borderImage?.Bitmap is not null)
            {
                target.DrawImage(borderImage.Bitmap, destination);
            }

            target.DrawImage(enhancementImage.Bitmap, destination);
            return hasNamedImage;
        }

        public static void DrawEnhancementAt(Graphics iTarget, Rectangle iDest, int iImageIndex, Origin.Grade iGrade, ImageAttributes imageAttributes)
        {
            if (iImageIndex < 0 || iImageIndex >= Enhancements.Count) return;
            var image = Enhancements[iImageIndex]?.Bitmap;
            if (image is null) return;

            ConfigureGraphics(iTarget);
            if (TryGetBorderBitmap(OriginIndex, GetBorderState(iGrade), out var borderImage) && borderImage?.Bitmap is not null)
            {
                var borderRect = new Rectangle(0, 0, borderImage.Size.Width, borderImage.Size.Height);
                iTarget.DrawImage(borderImage.Bitmap, iDest, borderRect.X, borderRect.Y, borderRect.Width, borderRect.Height, GraphicsUnit.Pixel, imageAttributes);
            }
            var srcRect = new Rectangle(0, 0, Enhancements[iImageIndex].Size.Width, Enhancements[iImageIndex].Size.Height);
            iTarget.DrawImage(image, iDest, srcRect.X, srcRect.Y, srcRect.Width, srcRect.Height, GraphicsUnit.Pixel, imageAttributes);
        }

        public static void DrawEnhancementAt(Graphics iTarget, Rectangle iDest, int iImageIndex, int enhancementId, Enums.eType typeId, Enums.eEnhGrade grade)
        {
            if (typeId == Enums.eType.Normal &&
                TryDrawClassicVariantAt(
                    iTarget,
                    iDest,
                    DatabaseAPI.ResolveClassicEnhancementVariant(enhancementId, grade, OriginIndex),
                    OriginIndex,
                    fallbackImageIndex: iImageIndex))
            {
                return;
            }

            if (iImageIndex < 0 || iImageIndex >= Enhancements.Count) return;
            var image = Enhancements[iImageIndex]?.Bitmap;
            if (image is null) return;

            ConfigureGraphics(iTarget);
            if (TryGetBorderBitmap(OriginIndex, ResolveBorderState(enhancementId, typeId, grade), out var borderImage) && borderImage?.Bitmap is not null)
            {
                iTarget.DrawImage(borderImage.Bitmap, iDest);
            }
            iTarget.DrawImage(image, iDest);
        }

        public static void DrawEnhancementAt(Graphics iTarget, Rectangle iDest, int iImageIndex, int enhancementId, Enums.eType typeId, Enums.eEnhGrade grade, ImageAttributes imageAttributes)
        {
            if (typeId == Enums.eType.Normal &&
                TryDrawClassicVariantAt(
                    iTarget,
                    iDest,
                    DatabaseAPI.ResolveClassicEnhancementVariant(enhancementId, grade, OriginIndex),
                    OriginIndex,
                    imageAttributes,
                    iImageIndex))
            {
                return;
            }

            if (iImageIndex < 0 || iImageIndex >= Enhancements.Count) return;
            var image = Enhancements[iImageIndex]?.Bitmap;
            if (image is null) return;

            ConfigureGraphics(iTarget);
            if (TryGetBorderBitmap(OriginIndex, ResolveBorderState(enhancementId, typeId, grade), out var borderImage) && borderImage?.Bitmap is not null)
            {
                var borderRect = new Rectangle(0, 0, borderImage.Size.Width, borderImage.Size.Height);
                iTarget.DrawImage(borderImage.Bitmap, iDest, borderRect.X, borderRect.Y, borderRect.Width, borderRect.Height, GraphicsUnit.Pixel, imageAttributes);
            }
            var srcRect = new Rectangle(0, 0, Enhancements[iImageIndex].Size.Width, Enhancements[iImageIndex].Size.Height);
            iTarget.DrawImage(image, iDest, srcRect.X, srcRect.Y, srcRect.Width, srcRect.Height, GraphicsUnit.Pixel, imageAttributes);
        }

        public static void DrawEnhancementSet(Graphics iTarget, int iImageIndex)
        {
            DrawEnhancementSet(iTarget, Rectangle.Truncate(iTarget.ClipBounds), iImageIndex);
        }

        public static void DrawEnhancementSet(Graphics iTarget, Rectangle iDest, int setId)
        {
            if (!TryGetSetBorderBitmap(setId, out var borderImage) || borderImage?.Bitmap is null) return;
            if (!Sets.TryGetValue(setId, out var setImage) || setImage?.Bitmap is null) return;

            ConfigureGraphics(iTarget);
            iTarget.DrawImage(borderImage.Bitmap, iDest);
            iTarget.DrawImage(setImage.Bitmap, iDest);
        }

        public static void DrawEnhancementSetVariant(Graphics iTarget, Rectangle iDest, int setId, SetVariantKind variantKind, string? badgeText = null)
        {
            if (!TryGetSetVariantBorderBitmap(variantKind, out var borderImage) || borderImage?.Bitmap is null) return;
            if (!Sets.TryGetValue(setId, out var setImage) || setImage?.Bitmap is null) return;

            ConfigureGraphics(iTarget);
            iTarget.DrawImage(borderImage.Bitmap, iDest);
            iTarget.DrawImage(setImage.Bitmap, iDest);
            DrawSetVariantBadge(iTarget, iDest, badgeText);
        }
        #endregion

        #region Retrieval Helpers

        public static ExtendedBitmap GetPowersetImage(IPower? power)
        {
            var powerSet = power?.GetPowerSet();
            if (powerSet is null) return UnknownIcon;

            var index = DatabaseAPI.Database.Powersets.TryFindIndex(ps => ps != null && ps.ImageName.Equals(powerSet.ImageName));
            if (index.Equals(-1)) return UnknownIcon;

            Powersets.TryGetValue(index, out var extendedBitmap);
            return extendedBitmap ?? UnknownIcon;
        }

        public static ExtendedBitmap GetPowersetImage(IPowerset? powerset)
        {
            var index = DatabaseAPI.Database.Powersets.TryFindIndex(ps => ps != null && powerset != null && ps.ImageName.Equals(powerset.ImageName));
            if (index.Equals(-1)) return UnknownIcon;
            Powersets.TryGetValue(index, out var extendedBitmap);
            return extendedBitmap ?? UnknownIcon;
        }

        public static ExtendedBitmap GetPowerImage(IPower? power)
        {
            return TryGetPowerBitmap(power, out var powerImage)
                ? powerImage ?? UnknownIcon
                : UnknownIcon;
        }

        public static bool TryGetPowerBitmap(IPower? power, [NotNullWhen(true)] out ExtendedBitmap? powerImage)
        {
            powerImage = null;
            return power != null && TryGetNamedPowerBitmap(power.IconName, out powerImage);
        }

        public static string GetEnhancementsPath()
        {
            return Path.Combine(AppDataPaths.BaseAssetsPath, "Enhancements");
        }

        public static string GetAlignmentsPath()
        {
            return Path.Combine(AppDataPaths.BaseAssetsPath, "Alignments");
        }

        public static string GetDbAlignmentsPath()
        {
            return Path.Combine(GetProviderAssetsPath(), "Alignments");
        }

        public static string GetDbEnhancementsPath()
        {
            return Path.Combine(GetProviderAssetsPath(), "Enhancements");
        }

        public static string? ResolveNamedAlignmentImagePath(string? imageName)
        {
            if (string.IsNullOrWhiteSpace(imageName))
            {
                return null;
            }

            foreach (var root in Session.ProviderRoots)
            {
                var dbPath = Path.Combine(root, "Assets", "Alignments", imageName);
                if (File.Exists(dbPath)) return dbPath;
            }

            var basePath = Path.Combine(GetAlignmentsPath(), imageName);
            return File.Exists(basePath) ? basePath : null;
        }

        public static bool TryGetNamedAlignmentBitmap(string? imageName, [NotNullWhen(true)] out ExtendedBitmap? alignmentImage)
        {
            alignmentImage = null;
            if (string.IsNullOrWhiteSpace(imageName))
            {
                return false;
            }

            var imagePath = ResolveNamedAlignmentImagePath(imageName);
            if (string.IsNullOrWhiteSpace(imagePath))
            {
                return false;
            }

            if (!File.Exists(imagePath))
            {
                return false;
            }

            return Session.TryGetOrLoadNamed(
                "alignment", NamedAlignmentImages, imagePath, out alignmentImage);
        }

        public static bool TryGetNamedPowerBitmap(string? imageName, [NotNullWhen(true)] out ExtendedBitmap? powerImage)
        {
            powerImage = null;
            if (string.IsNullOrWhiteSpace(imageName))
            {
                return false;
            }

            var imagePath = ResolveNamedPowerImagePath(imageName);
            if (string.IsNullOrWhiteSpace(imagePath))
            {
                return false;
            }

            return Session.TryGetOrLoadNamed(
                "power", NamedPowerImages, imagePath, out powerImage);
        }

        public static string? ResolveNamedEnhancementImagePath(string? imageName)
        {
            if (string.IsNullOrWhiteSpace(imageName))
            {
                return null;
            }

            return Session.TryResolveIndexedImagePath(
                "enhancement-path",
                BucketEnhancements,
                imageName,
                BuildNamedImageCandidates(imageName),
                out var resolvedPath)
                ? resolvedPath
                : null;
        }

        internal static string? ResolveArchetypeImagePath(string? className)
        {
            if (string.IsNullOrWhiteSpace(className))
            {
                return null;
            }

            return Session.TryResolveIndexedImagePath(
                "archetype-path",
                BucketArchetypes,
                className,
                BuildArchetypeImageCandidates(className),
                out var resolvedPath)
                ? resolvedPath
                : null;
        }

        internal static string? ResolvePowersetImagePath(string? imageName)
        {
            if (string.IsNullOrWhiteSpace(imageName))
            {
                return null;
            }

            return Session.TryResolveIndexedImagePath(
                "powerset-path",
                BucketPowersets,
                imageName,
                BuildPowersetImageCandidates(imageName),
                out var resolvedPath)
                ? resolvedPath
                : null;
        }

        internal static string? ResolveNamedPowerImagePath(string? imageName)
        {
            if (string.IsNullOrWhiteSpace(imageName))
            {
                return null;
            }

            return Session.TryResolveIndexedImagePath(
                "power-path",
                BucketPowers,
                imageName,
                BuildPowerImageCandidates(imageName),
                out var resolvedPath)
                ? resolvedPath
                : null;
        }

        internal static string? ResolveEnhancementSetImagePath(string? imageName)
        {
            if (string.IsNullOrWhiteSpace(imageName))
            {
                return null;
            }

            if (Session.TryResolveIndexedImagePath(
                    "set-path",
                    BucketSets,
                    imageName,
                    BuildNamedImageCandidates(imageName),
                    out var resolvedPath))
            {
                return resolvedPath;
            }

            return Session.TryResolveIndexedImagePath(
                "set-enhancement-path",
                BucketEnhancements,
                imageName,
                BuildNamedImageCandidates(imageName),
                out resolvedPath)
                ? resolvedPath
                : null;
        }

        public static bool TryGetNamedEnhancementBitmap(string? imageName, [NotNullWhen(true)] out ExtendedBitmap? enhancementImage)
        {
            enhancementImage = null;
            if (string.IsNullOrWhiteSpace(imageName))
            {
                return false;
            }

            var imagePath = ResolveNamedEnhancementImagePath(imageName);
            if (string.IsNullOrWhiteSpace(imagePath))
            {
                return false;
            }

            return Session.TryGetOrLoadNamed(
                "enhancement", NamedEnhancementImages, imagePath, out enhancementImage);
        }

        public static int ResolveBuildOriginIndex(int? preferredOriginIndex = null)
        {
            if (preferredOriginIndex.HasValue &&
                DatabaseAPI.Database?.Origins != null &&
                preferredOriginIndex.Value >= 0 &&
                preferredOriginIndex.Value < DatabaseAPI.Database.Origins.Count)
            {
                return preferredOriginIndex.Value;
            }

            var characterOrigin = MidsContext.Character?.Origin ?? -1;
            if (DatabaseAPI.Database?.Origins != null &&
                characterOrigin >= 0 &&
                characterOrigin < DatabaseAPI.Database.Origins.Count)
            {
                return characterOrigin;
            }

            if (DatabaseAPI.Database?.Origins != null &&
                OriginIndex >= 0 &&
                OriginIndex < DatabaseAPI.Database.Origins.Count)
            {
                return OriginIndex;
            }

            return 0;
        }

        public static string? ResolveNamedOverlayImagePath(string? imageName)
        {
            if (string.IsNullOrWhiteSpace(imageName))
            {
                return null;
            }

            return Session.TryResolveIndexedImagePath(
                "overlay-path",
                BucketOverlay,
                imageName,
                [imageName],
                out var resolvedPath)
                ? resolvedPath
                : null;
        }

        public static bool TryGetNamedOverlayBitmap(string? imageName, [NotNullWhen(true)] out ExtendedBitmap? overlayImage)
        {
            overlayImage = null;
            if (string.IsNullOrWhiteSpace(imageName))
            {
                return false;
            }

            var imagePath = ResolveNamedOverlayImagePath(imageName);
            if (string.IsNullOrWhiteSpace(imagePath))
            {
                return false;
            }

            return Session.TryGetOrLoadNamed(
                "overlay", NamedOverlayImages, imagePath, out overlayImage);
        }

        public static string GetPowersetsPath()
        {
            return Path.Combine(AppDataPaths.BaseAssetsPath, "Powersets");
        }

        public static string GetPowersPath()
        {
            return Path.Combine(AppDataPaths.BaseAssetsPath, "Powers");
        }

        public static string GetDbPowersPath()
        {
            return Path.Combine(GetProviderAssetsPath(), "Powers");
        }

        public static string GetDbPowerSetsPath()
        {
            return Path.Combine(GetProviderAssetsPath(), "Powersets");
        }

        private static string GetProviderAssetsPath()
        {
            if (!string.IsNullOrWhiteSpace(ProviderAssetRoot))
            {
                return Path.Combine(ProviderAssetRoot, "Assets");
            }

            var configuredPath = MidsContext.Config?.DataPath ?? string.Empty;
            if (string.IsNullOrWhiteSpace(configuredPath))
            {
                return Path.Combine(AppContext.BaseDirectory, "Assets");
            }

            // Compatibility for the transitional folder-based MHD path. Provider
            // packages set ProviderAssetRoot to their extracted cache directory.
            return Path.Combine(configuredPath, "Assets");
        }

        public static bool TryGetBorderBitmap(IEnhancement enhancement, Enums.eEnhGrade grade, [NotNullWhen(true)] out ExtendedBitmap? borderImage)
        {
            borderImage = null;
            if (enhancement == null)
            {
                return false;
            }

            return TryGetBorderBitmap(OriginIndex, ResolveBorderState(enhancement, grade), out borderImage);
        }

        public static bool TryGetBorderBitmap(Origin.Grade grade, [NotNullWhen(true)] out ExtendedBitmap? borderImage)
        {
            borderImage = null;
            return TryGetBorderBitmap(OriginIndex, GetBorderState(grade), out borderImage);
        }

        public static bool TryGetClassicGradeBorderBitmap(
            Enums.eEnhGrade grade,
            int buildOriginIndex,
            [NotNullWhen(true)] out ExtendedBitmap? borderImage)
        {
            borderImage = null;
            var resolvedOriginIndex = ResolveBuildOriginIndex(buildOriginIndex);
            var enhancements = DatabaseAPI.Database.Enhancements;
            for (var enhancementIndex = 0; enhancementIndex < enhancements.Length; enhancementIndex++)
            {
                var enhancement = enhancements[enhancementIndex];
                if (enhancement?.TypeID != Enums.eType.Normal)
                {
                    continue;
                }

                var variant = DatabaseAPI.ResolveClassicEnhancementVariant(
                    enhancementIndex,
                    grade,
                    resolvedOriginIndex);
                if (variant != null &&
                    TryGetClassicVariantBorderBitmap(variant, resolvedOriginIndex, out borderImage) &&
                    borderImage?.Bitmap != null)
                {
                    return true;
                }
            }

            return TryGetBorderBitmap(
                resolvedOriginIndex,
                GetBorderState(ToGfxGrade(Enums.eType.Normal, grade)),
                out borderImage);
        }

        public static bool TryGetSetBorderBitmap(int setId, [NotNullWhen(true)] out ExtendedBitmap? borderImage)
        {
            borderImage = null;
            if (setId < 0 || setId >= DatabaseAPI.Database.EnhancementSets.Count)
            {
                return TryGetBorderBitmap(OriginIndex, BorderState.SetCrafted, out borderImage);
            }

            return TryGetSetBorderBitmap(DatabaseAPI.Database.EnhancementSets[setId], out borderImage);
        }

        public static bool TryGetSetBorderBitmap(EnhancementSet enhancementSet, [NotNullWhen(true)] out ExtendedBitmap? borderImage)
        {
            borderImage = null;
            if (enhancementSet == null)
            {
                return false;
            }

            return TryGetBorderBitmap(OriginIndex, ResolveSetBorderState(enhancementSet), out borderImage);
        }

        public static bool TryGetSetVariantBorderBitmap(SetVariantKind variantKind, [NotNullWhen(true)] out ExtendedBitmap? borderImage)
        {
            borderImage = null;
            return TryGetBorderBitmap(OriginIndex, ResolveSetBorderState(variantKind), out borderImage);
        }

        public static bool TryGetClassicVariantBorderBitmap(
            ClassicEnhancementVariantView? variant,
            int buildOriginIndex,
            [NotNullWhen(true)] out ExtendedBitmap? borderImage)
        {
            borderImage = null;
            if (variant == null)
            {
                return false;
            }

            var resolvedOriginIndex = ResolveBuildOriginIndex(buildOriginIndex);
            foreach (var candidate in BuildClassicVariantBorderImageCandidates(variant, resolvedOriginIndex)
                         .Where(candidate => !string.IsNullOrWhiteSpace(candidate))
                         .Distinct(StringComparer.OrdinalIgnoreCase))
            {
                if (TryGetNamedOverlayBitmap(candidate, out borderImage) && borderImage?.Bitmap != null)
                {
                    return true;
                }
            }

            // Final fallback for incomplete data packs: use the generic grade border.
            System.Diagnostics.Debug.WriteLine(
                $"Classic enhancement border missing for '{variant.Name}' ({variant.Tier}, {variant.Flavor}); using the generic grade frame.");
            var fallbackGrade = ToGfxGrade(Enums.eType.Normal, variant.DisplayGrade);
            return TryGetBorderBitmap(resolvedOriginIndex, GetBorderState(fallbackGrade), out borderImage);
        }

        public static bool TryDrawClassicVariantAt(
            Graphics iTarget,
            Rectangle iDest,
            ClassicEnhancementVariantView? variant,
            int buildOriginIndex,
            ImageAttributes? imageAttributes = null,
            int fallbackImageIndex = -1)
        {
            if (variant == null)
            {
                return false;
            }

            TryGetNamedEnhancementBitmap(variant.Icon, out var enhancementImage);
            if (enhancementImage?.Bitmap == null &&
                fallbackImageIndex >= 0 &&
                fallbackImageIndex < Enhancements.Count)
            {
                enhancementImage = Enhancements[fallbackImageIndex];
            }

            if (enhancementImage?.Bitmap == null)
            {
                return false;
            }

            ConfigureGraphics(iTarget);
            TryGetClassicVariantBorderBitmap(variant, buildOriginIndex, out var borderImage);
            var borderBitmap = borderImage?.Bitmap;
            if (imageAttributes == null)
            {
                if (borderBitmap is not null)
                {
                    iTarget.DrawImage(borderBitmap, iDest);
                }

                iTarget.DrawImage(enhancementImage.Bitmap, iDest);
                return true;
            }

            var srcRect = new Rectangle(0, 0, enhancementImage.Size.Width, enhancementImage.Size.Height);
            if (borderBitmap is not null)
            {
                var borderRect = new Rectangle(0, 0, borderBitmap.Width, borderBitmap.Height);
                iTarget.DrawImage(borderBitmap, iDest, borderRect.X, borderRect.Y, borderRect.Width, borderRect.Height, GraphicsUnit.Pixel, imageAttributes);
            }

            iTarget.DrawImage(enhancementImage.Bitmap, iDest, srcRect.X, srcRect.Y, srcRect.Width, srcRect.Height, GraphicsUnit.Pixel, imageAttributes);
            return true;
        }

        #endregion

        #region Logic Helpers

        public static void SetOrigin(string? iOrigin)
        {
            if (iOrigin != null) OriginIndex = DatabaseAPI.GetOriginIDByName(iOrigin);
        }

        public static Origin.Grade ToGfxGrade(Enums.eType iType)
        {
            return iType switch
            {
                Enums.eType.None => Origin.Grade.None,
                Enums.eType.Normal => Origin.Grade.TrainingO,
                Enums.eType.InventO => Origin.Grade.IO,
                Enums.eType.SpecialO => Origin.Grade.HO,
                Enums.eType.SetO => Origin.Grade.SetO,
                _ => Origin.Grade.None
            };
        }

        public static Origin.Grade ToGfxGrade(Enums.eType iType, Enums.eEnhGrade iGrade)
        {
            switch (iType)
            {
                case Enums.eType.Normal:
                    return iGrade switch
                    {
                        Enums.eEnhGrade.TrainingO => Origin.Grade.TrainingO,
                        Enums.eEnhGrade.DualO => Origin.Grade.DualO,
                        Enums.eEnhGrade.SingleO => Origin.Grade.SingleO,
                        _ => Origin.Grade.None
                    };
                case Enums.eType.InventO: return Origin.Grade.IO;
                case Enums.eType.SpecialO: return Origin.Grade.HO;
                case Enums.eType.SetO: return Origin.Grade.SetO;
                default: return Origin.Grade.None;
            }
        }

        private static bool TryGetBorderBitmap(int originIndex, BorderState borderState, [NotNullWhen(true)] out ExtendedBitmap? borderImage)
        {
            borderImage = null;
            return Borders.TryGetValue(new Point(originIndex, (int)borderState), out borderImage) && borderImage?.Bitmap is not null;
        }

        private static BorderState GetBorderState(Origin.Grade grade)
        {
            return grade switch
            {
                Origin.Grade.TrainingO => BorderState.Training,
                Origin.Grade.DualO => BorderState.DualOrigin,
                Origin.Grade.SingleO => BorderState.SingleOrigin,
                Origin.Grade.HO => BorderState.Special,
                Origin.Grade.IO => BorderState.Invention,
                Origin.Grade.SetO => BorderState.SetCrafted,
                Origin.Grade.Attuned => BorderState.SetAttuned,
                _ => BorderState.Special
            };
        }

        private static BorderState ResolveBorderState(int enhancementId, Enums.eType typeId, Enums.eEnhGrade grade)
        {
            if (typeId == Enums.eType.SetO)
            {
                return ResolveSetBorderState(enhancementId);
            }

            return typeId switch
            {
                Enums.eType.Normal => grade switch
                {
                    Enums.eEnhGrade.DualO => BorderState.DualOrigin,
                    Enums.eEnhGrade.SingleO => BorderState.SingleOrigin,
                    _ => BorderState.Training
                },
                Enums.eType.InventO => BorderState.Invention,
                Enums.eType.SpecialO => BorderState.Special,
                _ => BorderState.Special
            };
        }

        private static BorderState ResolveBorderState(IEnhancement enhancement, Enums.eEnhGrade grade)
        {
            if (enhancement.TypeID == Enums.eType.SetO)
            {
                return ResolveSetBorderState(enhancement);
            }

            return enhancement.TypeID switch
            {
                Enums.eType.Normal => grade switch
                {
                    Enums.eEnhGrade.DualO => BorderState.DualOrigin,
                    Enums.eEnhGrade.SingleO => BorderState.SingleOrigin,
                    _ => BorderState.Training
                },
                Enums.eType.InventO => BorderState.Invention,
                Enums.eType.SpecialO => BorderState.Special,
                _ => BorderState.Special
            };
        }

        private static BorderState ResolveSetBorderState(int enhancementId)
        {
            if (enhancementId < 0 || enhancementId >= DatabaseAPI.Database.Enhancements.Length)
            {
                return BorderState.SetCrafted;
            }

            return ResolveSetBorderState(DatabaseAPI.GetSetVariantKind(enhancementId));
        }

        private static BorderState ResolveSetBorderState(IEnhancement enhancement)
        {
            return ResolveSetBorderState(enhancement.StaticIndex);
        }

        private static BorderState ResolveSetBorderState(EnhancementSet enhancementSet)
        {
            var setId = DatabaseAPI.Database.EnhancementSets.TryFindIndex(set =>
                ReferenceEquals(set, enhancementSet) ||
                string.Equals(set?.Uid, enhancementSet.Uid, StringComparison.OrdinalIgnoreCase));
            var variants = DatabaseAPI.GetAvailableSetVariants(setId);
            if (variants.Count == 1)
            {
                return ResolveSetBorderState(variants[0]);
            }

            return BorderState.SetCrafted;
        }

        private static BorderState ResolveSetBorderState(SetVariantKind variantKind)
        {
            return variantKind switch
            {
                SetVariantKind.Attuned => BorderState.SetAttuned,
                SetVariantKind.Superior => BorderState.SetSuperiorAttuned,
                SetVariantKind.SuperiorAttuned => BorderState.SetSuperiorAttuned,
                _ => BorderState.SetCrafted
            };
        }

        #endregion

        #region File and Image Helpers
        internal struct ImageInfo
        {
            public string FileName { get; set; }
            public string RelativeDirectory { get; set; }
            public string Bucket { get; set; }
            public string Path { get; set; }
            public bool IsBase { get; set; }
        }

        /// <summary>
        /// Immutable filename index for a selected image bucket. Provider images are inserted
        /// before common images, preserving overlay precedence without sorting and scanning the
        /// complete bucket for every enhancement in the database.
        /// </summary>
        private sealed class ImagePathLookup
        {
            private readonly Dictionary<string, string> _exact = new(StringComparer.OrdinalIgnoreCase);
            private readonly Dictionary<string, string> _normalized = new(StringComparer.OrdinalIgnoreCase);

            public ImagePathLookup(IEnumerable<ImageInfo> images)
            {
                foreach (var image in images.OrderBy(item => item.IsBase ? 1 : 0))
                {
                    if (string.IsNullOrWhiteSpace(image.FileName) || string.IsNullOrWhiteSpace(image.Path))
                    {
                        continue;
                    }

                    _exact.TryAdd(image.FileName, image.Path);
                    var normalized = NormalizeImageNameKey(image.FileName);
                    if (!string.IsNullOrWhiteSpace(normalized))
                    {
                        _normalized.TryAdd(normalized, image.Path);
                    }
                }
            }

            public bool TryFind(IEnumerable<string> candidates, out string path)
            {
                foreach (var candidate in candidates
                             .Where(value => !string.IsNullOrWhiteSpace(value))
                             .Distinct(StringComparer.OrdinalIgnoreCase))
                {
                    if (_exact.TryGetValue(candidate, out path))
                    {
                        return true;
                    }

                    var normalized = NormalizeImageNameKey(candidate);
                    if (!string.IsNullOrWhiteSpace(normalized) && _normalized.TryGetValue(normalized, out path))
                    {
                        return true;
                    }
                }

                path = string.Empty;
                return false;
            }
        }

        private static IEnumerable<ImageInfo> GetBaseImages()
        {
            return GetImagesFromRoot(AppDataPaths.BaseAssetsPath, isBase: true);
        }

        private static IEnumerable<ImageInfo> GetExtendedImages(string path)
        {
            if (string.IsNullOrWhiteSpace(path))
            {
                return [];
            }

            return GetImagesFromRoot(Path.Combine(path, "Assets"), isBase: false);
        }

        private static ILookup<string, ImageInfo> BuildImageGroups()
        {
            return Images.ToLookup(img => img.Bucket, StringComparer.OrdinalIgnoreCase);
        }

        private static IEnumerable<ImageInfo> GetImagesFromRoot(string rootPath, bool isBase)
        {
            var retList = new List<ImageInfo>();
            if (!Directory.Exists(rootPath))
            {
                return retList;
            }

            var files = Directory.GetFiles(rootPath, ImageFilter, SearchOption.AllDirectories);
            foreach (var file in files)
            {
                var relativePath = Path.GetRelativePath(rootPath, file);
                var relativeDirectory = Path.GetDirectoryName(relativePath) ?? string.Empty;
                var fInfo = new FileInfo(file);
                retList.Add(new ImageInfo
                {
                    FileName = fInfo.Name,
                    RelativeDirectory = relativeDirectory,
                    Bucket = ClassifyImageBucket(relativeDirectory),
                    Path = file,
                    IsBase = isBase
                });
            }

            return retList;
        }

        private static string ClassifyImageBucket(string relativeDirectory)
        {
            var key = NormalizeRelativePathKey(relativeDirectory);
            return key switch
            {
                BucketArchetypes => BucketArchetypes,
                BucketClasses => BucketClasses,
                BucketEnhancements => BucketEnhancements,
                BucketOrigins => BucketOrigins,
                BucketOverlay => BucketOverlay,
                BucketPowers => BucketPowers,
                BucketPowersets => BucketPowersets,
                BucketSets => BucketSets,
                BucketTypesRoot => BucketTypesRoot,
                BucketTypeGrades => BucketTypeGrades,
                BucketTypeSets => BucketTypeSets,
                _ => string.Empty
            };
        }

        private static string NormalizeRelativePathKey(string? relativeDirectory)
        {
            if (string.IsNullOrWhiteSpace(relativeDirectory))
            {
                return string.Empty;
            }

            var segments = relativeDirectory
                .Split([Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar], StringSplitOptions.RemoveEmptyEntries)
                .Select(NormalizeImageNameKey)
                .Where(segment => !string.IsNullOrWhiteSpace(segment))
                .ToArray();

            return segments.Length == 0 ? string.Empty : string.Join("/", segments);
        }

        private static bool TryFindImagePath(IEnumerable<ImageInfo> images, IEnumerable<string> candidates, out string path)
        {
            path = string.Empty;
            var orderedImages = images.OrderBy(i => i.IsBase ? 1 : 0).ToList();
            foreach (var candidate in candidates.Where(c => !string.IsNullOrWhiteSpace(c)).Distinct(StringComparer.OrdinalIgnoreCase))
            {
                var exact = orderedImages.FirstOrDefault(i => i.FileName.Equals(candidate, StringComparison.OrdinalIgnoreCase));
                if (!string.IsNullOrWhiteSpace(exact.Path))
                {
                    path = exact.Path;
                    return true;
                }

                var normalizedCandidate = NormalizeImageNameKey(candidate);
                if (string.IsNullOrWhiteSpace(normalizedCandidate))
                {
                    continue;
                }

                var normalized = orderedImages.FirstOrDefault(i =>
                    NormalizeImageNameKey(i.FileName).Equals(normalizedCandidate, StringComparison.OrdinalIgnoreCase));
                if (!string.IsNullOrWhiteSpace(normalized.Path))
                {
                    path = normalized.Path;
                    return true;
                }
            }

            return false;
        }

        private static bool TryFindImagePath(ImagePathLookup images, IEnumerable<string> candidates, out string path)
        {
            return images.TryFind(candidates, out path);
        }

        internal static string NormalizeImageNameKey(string? value)
        {
            var raw = Path.GetFileNameWithoutExtension(value ?? string.Empty);
            if (string.IsNullOrWhiteSpace(raw))
            {
                return string.Empty;
            }

            return new string(raw.Where(char.IsLetterOrDigit).Select(char.ToLowerInvariant).ToArray());
        }

        private static IEnumerable<string> BuildArchetypeImageCandidates(string className)
        {
            if (string.IsNullOrWhiteSpace(className))
            {
                yield break;
            }

            yield return $"{className}.png";

            var trimmed = className.StartsWith("Class_", StringComparison.OrdinalIgnoreCase)
                ? className["Class_".Length..]
                : className;
            yield return $"{trimmed}.png";
            yield return $"archetypeicon_{trimmed.ToLowerInvariant()}.png";
            yield return $"v_archetypeicon_{trimmed.ToLowerInvariant()}.png";
        }

        private static IEnumerable<string> BuildOriginImageCandidates(string originName)
        {
            if (string.IsNullOrWhiteSpace(originName))
            {
                yield break;
            }

            yield return $"{originName}.png";
            yield return $"{originName.ToLowerInvariant()}.png";
        }

        private static IEnumerable<string> BuildPowersetImageCandidates(string imageName)
        {
            if (string.IsNullOrWhiteSpace(imageName))
            {
                yield break;
            }

            yield return imageName;
            var fileName = Path.GetFileName(imageName);
            if (!string.IsNullOrWhiteSpace(fileName))
            {
                yield return fileName;
                yield return Path.ChangeExtension(fileName, ".png") ?? fileName;
            }
        }

        private static IEnumerable<string> BuildPowerImageCandidates(string imageName)
        {
            if (string.IsNullOrWhiteSpace(imageName))
            {
                yield break;
            }

            foreach (var candidate in new[]
                     {
                         imageName.Trim(),
                         Path.GetFileName(imageName.Trim())
                     }.Where(candidate => !string.IsNullOrWhiteSpace(candidate))
                     .Distinct(StringComparer.OrdinalIgnoreCase))
            {
                yield return candidate;
                var pngCandidate = Path.ChangeExtension(candidate, ".png");
                if (!string.IsNullOrWhiteSpace(pngCandidate))
                {
                    yield return pngCandidate;
                }

                var baseName = Path.GetFileNameWithoutExtension(candidate);
                if (!string.IsNullOrWhiteSpace(baseName))
                {
                    yield return baseName;
                    yield return $"{baseName}.png";
                }

                if (!candidate.EndsWith(".png", StringComparison.OrdinalIgnoreCase))
                {
                    yield return $"{candidate}.png";
                }
            }
        }

        private static IEnumerable<string> BuildNamedImageCandidates(string imageName)
        {
            if (string.IsNullOrWhiteSpace(imageName))
            {
                yield break;
            }

            var fileName = Path.GetFileName(imageName.Trim());
            yield return fileName;
            var pngName = Path.ChangeExtension(fileName, ".png");
            if (!string.IsNullOrWhiteSpace(pngName))
            {
                yield return pngName;
            }
        }

        private static ExtendedBitmap GetOrCreateResized(
            IDictionary<string, ExtendedBitmap> resizedByPath,
            string path,
            int size)
        {
            var key = string.IsNullOrWhiteSpace(path) ? $"<empty>:{size}" : Path.GetFullPath(path);
            if (resizedByPath.TryGetValue(key, out var cached))
            {
                return cached;
            }

            using var original = new ExtendedBitmap(path);
            var resized = ResizeTo(original, size);
            resizedByPath[key] = resized;
            return resized;
        }

        private static IEnumerable<string> BuildEnhancementTypeImageCandidates(Enums.eType type)
        {
            switch (type)
            {
                case Enums.eType.None:
                    yield return "None.png";
                    break;
                case Enums.eType.Normal:
                    yield return "normal.png";
                    break;
                case Enums.eType.InventO:
                    yield return "io.png";
                    break;
                case Enums.eType.SetO:
                    yield return "io_sets.png";
                    break;
                case Enums.eType.SpecialO:
                    yield return "special.png";
                    break;
            }
        }

        private static IEnumerable<string> BuildEnhancementGradeImageCandidates(Enums.eEnhGrade grade)
        {
            switch (grade)
            {
                case Enums.eEnhGrade.None:
                    yield return "None.png";
                    break;
                case Enums.eEnhGrade.TrainingO:
                    yield return "to.png";
                    break;
                case Enums.eEnhGrade.DualO:
                    yield return "do.png";
                    break;
                case Enums.eEnhGrade.SingleO:
                    yield return "so.png";
                    break;
            }
        }

        internal static IEnumerable<string> BuildSetTypeImageCandidates(string? shortName)
        {
            var canonicalShortName = DatabaseAPI.CanonicalizeSetTypeShortName(shortName);
            if (string.IsNullOrWhiteSpace(canonicalShortName))
            {
                yield break;
            }

            switch (canonicalShortName)
            {
                case "Untyped":
                    yield return "untyped.png";
                    break;
                case "MeleeAoEDamage":
                    yield return "melee_aoe.png";
                    break;
                case "MeleeDamage":
                    yield return "melee_single_target.png";
                    break;
                case "RangedAoEDamage":
                    yield return "ranged_aoe.png";
                    break;
                case "RangedDamage":
                    yield return "ranged_single_target.png";
                    break;
                case "RechargeIntensivePets":
                    yield return "pet_recharge.png";
                    break;
                case "UniversalDamage":
                    yield return "universal_damage.png";
                    break;
                case "DefenseDebuff":
                    yield return "defense_debuff.png";
                    break;
                case "ThreatDuration":
                    yield return "taunt.png";
                    break;
                case "ToHitDebuff":
                    yield return "tohit_debuff.png";
                    break;
                case "AccurateHealing":
                    yield return "accurate_heal.png";
                    break;
                case "AccurateDefenseDebuff":
                    yield return "accurate_defense_debuff.png";
                    break;
                case "AccurateToHitDebuff":
                    yield return "accurate_tohit_debuff.png";
                    break;
                case "EnduranceModification":
                    yield return "end_mod.png";
                    break;
                case "UniversalTravel":
                    yield return "travel.png";
                    break;
            }

            foreach (var candidateShortName in DatabaseAPI.GetSetTypeShortNameVariants(canonicalShortName).Distinct(StringComparer.OrdinalIgnoreCase))
            {
                yield return $"{candidateShortName}.png";
            }
        }

        private static IEnumerable<string> BuildSpecialRailImageCandidates(Mids_Reborn.Core.Utils.TypeGrade specialEnhancement)
        {
            if (!string.IsNullOrWhiteSpace(specialEnhancement.ShortName))
            {
                switch (specialEnhancement.ShortName)
                {
                    case "HO":
                        yield return "hamidon.png";
                        break;
                    case "SynHO":
                        yield return "synthetic_hamidon.png";
                        break;
                    case "HyO":
                        yield return "hydra.png";
                        break;
                    case "TnO":
                        yield return "titan.png";
                        break;
                    case "DSyncO":
                        yield return "d-sync.png";
                        yield return "dsync.png";
                        break;
                    case "Yin":
                        yield return "yin.png";
                        break;
                }

                yield return $"{specialEnhancement.ShortName}.png";
            }

            if (!string.IsNullOrWhiteSpace(specialEnhancement.Name))
            {
                switch (specialEnhancement.Name)
                {
                    case "Hamidon Origin":
                    case "Hamidon":
                        yield return "hamidon.png";
                        break;
                    case "Synthetic Hamidon":
                        yield return "synthetic_hamidon.png";
                        break;
                    case "Hydra Origin":
                    case "Hydra":
                        yield return "hydra.png";
                        break;
                    case "Titan Origin":
                    case "Titan":
                        yield return "titan.png";
                        break;
                    case "D-Sync Origin":
                    case "D-Sync":
                        yield return "d-sync.png";
                        yield return "dsync.png";
                        break;
                    case "Yin's Talisman":
                        yield return "yin.png";
                        break;
                }

                yield return $"{specialEnhancement.Name}.png";
            }
        }

        private static IEnumerable<string> BuildBorderImageCandidates(Origin origin, BorderState borderState)
        {
            if (origin == null)
            {
                yield break;
            }

            switch (borderState)
            {
                case BorderState.Training:
                    yield return "generic.png";
                    break;
                case BorderState.DualOrigin:
                    yield return $"{origin.Grades[(int)Origin.Grade.DualO]}.png";
                    break;
                case BorderState.SingleOrigin:
                    yield return $"{origin.Grades[(int)Origin.Grade.SingleO]}.png";
                    break;
                case BorderState.Special:
                    yield return "uber.png";
                    break;
                case BorderState.Invention:
                case BorderState.SetCrafted:
                    yield return "invention.png";
                    break;
                case BorderState.SetAttuned:
                    yield return "attuned.png";
                    break;
                case BorderState.SetSuperiorAttuned:
                    yield return "superior_attuned.png";
                    break;
            }
        }

        private static void DrawSetVariantBadge(Graphics target, Rectangle bounds, string? badgeText)
        {
            if (string.IsNullOrWhiteSpace(badgeText))
            {
                return;
            }

            var badgeBounds = new Rectangle(bounds.Right - 18, bounds.Bottom - 14, 16, 12);
            using var backgroundBrush = new SolidBrush(Color.FromArgb(220, 16, 20, 28));
            using var textBrush = new SolidBrush(Color.White);
            using var badgeFont = new Font(SystemFonts.MessageBoxFont.FontFamily, 6.75f, FontStyle.Bold, GraphicsUnit.Point);
            using var stringFormat = new StringFormat
            {
                Alignment = StringAlignment.Center,
                LineAlignment = StringAlignment.Center
            };

            target.FillRectangle(backgroundBrush, badgeBounds);
            target.DrawString(badgeText, badgeFont, textBrush, badgeBounds, stringFormat);
        }
        private static IEnumerable<string> BuildClassicVariantBorderImageCandidates(
            ClassicEnhancementVariantView variant,
            int buildOriginIndex)
        {
            if (variant == null)
            {
                yield break;
            }

            switch (variant.DisplayGrade)
            {
                case Enums.eEnhGrade.TrainingO:
                    yield return "generic.png";
                    yield break;
                case Enums.eEnhGrade.SingleO:
                    foreach (var alias in BuildOriginOverlayAliases(variant.PrimaryOrigin))
                    {
                        yield return $"{alias}.png";
                    }
                    break;
                case Enums.eEnhGrade.DualO:
                    var primaryAliases = BuildOriginOverlayAliases(variant.PrimaryOrigin).ToArray();
                    var secondaryAliases = BuildOriginOverlayAliases(variant.SecondaryOrigin).ToArray();
                    if (primaryAliases.Length > 0 && secondaryAliases.Length > 0)
                    {
                        foreach (var primaryAlias in primaryAliases)
                        {
                            foreach (var secondaryAlias in secondaryAliases)
                            {
                                yield return $"{primaryAlias}_{secondaryAlias}.png";
                            }
                        }

                        foreach (var secondaryAlias in secondaryAliases)
                        {
                            foreach (var primaryAlias in primaryAliases)
                            {
                                yield return $"{secondaryAlias}_{primaryAlias}.png";
                            }
                        }
                    }
                    else if (!string.IsNullOrWhiteSpace(variant.PrimaryOrigin))
                    {
                        foreach (var alias in BuildOriginOverlayAliases(variant.PrimaryOrigin))
                        {
                            yield return $"{alias}.png";
                        }
                    }

                    if (DatabaseAPI.Database?.Origins != null &&
                        buildOriginIndex >= 0 &&
                        buildOriginIndex < DatabaseAPI.Database.Origins.Count)
                    {
                        var origin = DatabaseAPI.Database.Origins[buildOriginIndex];
                        if (!string.IsNullOrWhiteSpace(origin?.Grades[(int)Origin.Grade.DualO]))
                        {
                            yield return $"{origin.Grades[(int)Origin.Grade.DualO]}.png";
                        }
                    }
                    break;
            }
        }

        private static IEnumerable<string> BuildOriginOverlayAliases(string? originName)
        {
            if (string.IsNullOrWhiteSpace(originName))
            {
                yield break;
            }

            foreach (var alias in BuildOverlayAliasesFromToken(originName))
            {
                yield return alias;
            }

            var originIndex = DatabaseAPI.GetOriginIDByName(originName);
            if (DatabaseAPI.Database?.Origins == null ||
                originIndex < 0 ||
                originIndex >= DatabaseAPI.Database.Origins.Count)
            {
                yield break;
            }

            var origin = DatabaseAPI.Database.Origins[originIndex];
            foreach (var token in new[]
                     {
                         origin?.Grades[(int)Origin.Grade.SingleO],
                         origin?.Grades[(int)Origin.Grade.DualO]
                     })
            {
                foreach (var alias in BuildOverlayAliasesFromToken(token))
                {
                    yield return alias;
                }
            }
        }

        private static IEnumerable<string> BuildOverlayAliasesFromToken(string? token)
        {
            if (string.IsNullOrWhiteSpace(token))
            {
                yield break;
            }

            var normalized = NormalizeImageNameKey(token);
            if (string.IsNullOrWhiteSpace(normalized))
            {
                yield break;
            }

            switch (normalized)
            {
                case "magso":
                case "magdo":
                case "mag":
                case "magic":
                    yield return "magic";
                    yield break;
                case "mutso":
                case "mutdo":
                case "mut":
                case "mutation":
                case "mutant":
                    yield return "mutant";
                    yield return "mutation";
                    yield break;
                case "natso":
                case "natdo":
                case "nat":
                case "natural":
                    yield return "natural";
                    yield break;
                case "sciso":
                case "scido":
                case "sci":
                case "science":
                    yield return "science";
                    yield break;
                case "techso":
                case "techdo":
                case "tech":
                case "technology":
                    yield return "tech";
                    yield return "technology";
                    yield break;
                default:
                    yield return normalized;
                    yield break;
            }
        }

        private static ExtendedBitmap ResizeTo(ExtendedBitmap original, int targetSizeLogical)
        {
            float scale = 96f; // Default DPI scale
            try
            {
                using var gdi = Graphics.FromHwnd(IntPtr.Zero);
                scale = gdi.DpiX;
            }
            catch { /* Fails in some non-interactive environments, use default */ }

            int targetSize = (int)(targetSizeLogical * (scale / 96f));

            if (original.Size.Width == targetSize && original.Size.Height == targetSize)
            {
                return new ExtendedBitmap(original); // Return a clone
            }

            var result = new ExtendedBitmap(targetSize, targetSize);
            using (var g = result.Graphics)
            {
                if (g != null && original.Bitmap != null)
                {
                    ConfigureGraphics(g);
                    g.DrawImage(original.Bitmap, 0, 0, targetSize, targetSize);
                }
            }
            return result;
        }

        private static void ConfigureGraphics(Graphics g)
        {
            g.CompositingMode = CompositingMode.SourceOver;
            g.CompositingQuality = CompositingQuality.HighQuality;
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            g.SmoothingMode = SmoothingMode.HighQuality;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
        }
        #endregion
    }
}
