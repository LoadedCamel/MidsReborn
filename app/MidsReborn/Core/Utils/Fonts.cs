using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Drawing;
using System.Drawing.Text;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;

namespace Mids_Reborn.Core.Utils
{
    internal static class Fonts
    {
        private const uint FrPrivate = 0x10;
        private static readonly object InitializationLock = new();
        private static readonly string[] BundledFontFiles =
        {
            "DejaVuSansMono.ttf",
            "DejaVuSansMono-Bold.ttf",
            "DejaVuSansMono-BoldOblique.ttf",
            "DejaVuSansMono-Oblique.ttf",
            "NotoSans-Black.ttf",
            "NotoSans-BlackItalic.ttf",
            "NotoSans-Bold.ttf",
            "NotoSans-BoldItalic.ttf",
            "NotoSans-ExtraBold.ttf",
            "NotoSans-ExtraBoldItalic.ttf",
            "NotoSans-ExtraLight.ttf",
            "NotoSans-ExtraLightItalic.ttf",
            "NotoSans-Italic.ttf",
            "NotoSans-Light.ttf",
            "NotoSans-LightItalic.ttf",
            "NotoSans-Medium.ttf",
            "NotoSans-MediumItalic.ttf",
            "NotoSans-Regular.ttf",
            "NotoSans-SemiBold.ttf",
            "NotoSans-SemiBoldItalic.ttf",
            "NotoSans-Thin.ttf",
            "NotoSans-ThinItalic.ttf"
        };

        [DllImport("gdi32.dll", EntryPoint = "AddFontResourceExW", ExactSpelling = true,
            CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern int AddFontResourceEx(string fileName, uint flags, IntPtr reserved);

        [DllImport("gdi32.dll", EntryPoint = "RemoveFontResourceExW", ExactSpelling = true,
            CharSet = CharSet.Unicode)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool RemoveFontResourceEx(string fileName, uint flags, IntPtr reserved);

        /// <summary>
        /// Available Fonts are
        /// DejaVu Sans Mono
        /// Noto Sans
        /// Noto Sans Black
        /// Noto Sans ExtraBold
        /// Noto Sans ExtraLight
        /// Noto Sans Light
        /// Noto Sans Medium
        /// Noto Sans SemiBold
        /// Noto Sans Thin
        /// </summary>

        private static PrivateFontCollection? _fontCollection;
        private static List<FontFamily>? _fontFamilies;
        
        internal static void BuildFontCollection()
        {
            lock (InitializationLock)
            {
                if (_fontCollection != null) return;

                var collection = new PrivateFontCollection();
                var registeredFiles = new List<string>();
                try
                {
                    foreach (var fileName in BundledFontFiles)
                    {
                        var path = Path.Combine(AppContext.BaseDirectory, "Fonts", fileName);
                        collection.AddFontFile(path);

                        // PrivateFontCollection serves GDI+; WinForms TextRenderer and
                        // designer-created Font("family") also need process-private GDI fonts.
                        if (AddFontResourceEx(path, FrPrivate, IntPtr.Zero) == 0)
                        {
                            throw new Win32Exception(Marshal.GetLastWin32Error(),
                                $"Could not register bundled font '{path}' for this process.");
                        }

                        registeredFiles.Add(path);
                    }

                    var families = collection.Families.ToList();
                    AppDomain.CurrentDomain.ProcessExit += (_, _) => UnregisterFonts(registeredFiles);
                    _fontFamilies = families;
                    _fontCollection = collection;
                }
                catch
                {
                    UnregisterFonts(registeredFiles);
                    collection.Dispose();
                    throw;
                }
            }
        }

        private static void UnregisterFonts(IEnumerable<string> paths)
        {
            foreach (var path in paths)
            {
                RemoveFontResourceEx(path, FrPrivate, IntPtr.Zero);
            }
        }

        public static FontFamily Family(string familyName)
        {
            if (_fontCollection == null) throw new NullReferenceException("Font collection has not been initialized");
            if (_fontFamilies == null) throw new NullReferenceException("Font collection has not been initialized");
            return _fontFamilies.First(x => x.Name.Equals(familyName));
        }
    }
}
