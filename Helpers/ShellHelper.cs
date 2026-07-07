using System;
using System.IO;
using System.Net.Http;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Interop;

namespace deskdock.Helpers
{
    public static class ShellHelper
    {
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Auto)]
        public struct SHFILEINFO
        {
            public IntPtr hIcon;
            public int iIcon;
            public uint dwAttributes;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)]
            public string szDisplayName;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 80)]
            public string szTypeName;
        }

        public const uint SHGFI_ICON = 0x100;
        public const uint SHGFI_LARGEICON = 0x0;
        public const uint SHGFI_SMALLICON = 0x1;
        public const uint SHGFI_USEFILEATTRIBUTES = 0x10;

        [DllImport("shell32.dll", CharSet = CharSet.Auto)]
        public static extern IntPtr SHGetFileInfo(string pszPath, uint dwFileAttributes, ref SHFILEINFO psfi, uint cbFileInfo, uint uFlags);

        [DllImport("user32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool DestroyIcon(IntPtr hIcon);

        private static readonly HttpClient _httpClient = new HttpClient();

        /// <summary>
        /// Resolves the target path of a shell shortcut (.lnk) using COM reflection
        /// </summary>
        public static string ResolveLnkShortcut(string shortcutPath)
        {
            try
            {
                Type? shellType = Type.GetTypeFromProgID("WScript.Shell");
                if (shellType == null) return shortcutPath;
                dynamic shell = Activator.CreateInstance(shellType)!;
                dynamic shortcut = shell.CreateShortcut(shortcutPath);
                string target = shortcut.TargetPath;
                return string.IsNullOrEmpty(target) ? shortcutPath : target;
            }
            catch
            {
                return shortcutPath;
            }
        }

        /// <summary>
        /// Creates a shell shortcut (.lnk) pointing to targetPath
        /// </summary>
        public static void CreateLnkShortcut(string shortcutPath, string targetPath)
        {
            try
            {
                Type? shellType = Type.GetTypeFromProgID("WScript.Shell");
                if (shellType == null) return;
                dynamic shell = Activator.CreateInstance(shellType)!;
                dynamic shortcut = shell.CreateShortcut(shortcutPath);
                shortcut.TargetPath = targetPath;
                if (File.Exists(targetPath))
                {
                    shortcut.WorkingDirectory = Path.GetDirectoryName(targetPath);
                }
                shortcut.Save();
            }
            catch { }
        }

        /// <summary>
        /// Creates an internet shortcut (.url) pointing to a web URL
        /// </summary>
        public static void CreateUrlShortcut(string shortcutPath, string url)
        {
            try
            {
                File.WriteAllLines(shortcutPath, new[]
                {
                    "[InternetShortcut]",
                    $"URL={url}"
                });
            }
            catch { }
        }

        /// <summary>
        /// Resolves the URL of an internet shortcut (.url)
        /// </summary>
        public static string ResolveUrlShortcut(string urlShortcutPath)
        {
            try
            {
                var lines = File.ReadAllLines(urlShortcutPath);
                foreach (var line in lines)
                 {
                    if (line.StartsWith("URL=", StringComparison.OrdinalIgnoreCase))
                    {
                        return line.Substring(4).Trim();
                    }
                }
            }
            catch { }
            return urlShortcutPath;
        }

        /// <summary>
        /// Gets the associated system icon for a file or folder path
        /// </summary>
        public static ImageSource? GetSystemIcon(string path)
        {
            try
            {
                SHFILEINFO shfi = new SHFILEINFO();
                // Check if directory
                uint flags = SHGFI_ICON | SHGFI_LARGEICON;
                
                IntPtr hImg = SHGetFileInfo(path, 0, ref shfi, (uint)Marshal.SizeOf(shfi), flags);
                if (hImg != IntPtr.Zero && shfi.hIcon != IntPtr.Zero)
                {
                    ImageSource img = Imaging.CreateBitmapSourceFromHIcon(
                        shfi.hIcon,
                        Int32Rect.Empty,
                        BitmapSizeOptions.FromEmptyOptions());
                    
                    DestroyIcon(shfi.hIcon);
                    return img;
                }
            }
            catch { }
            return null;
        }

        /// <summary>
        /// Gets the default system icon for a given file extension (e.g. ".html", ".txt")
        /// </summary>
        public static ImageSource? GetSystemIconForExtension(string extension)
        {
            try
            {
                SHFILEINFO shfi = new SHFILEINFO();
                uint flags = SHGFI_ICON | SHGFI_LARGEICON | SHGFI_USEFILEATTRIBUTES;
                IntPtr hImg = SHGetFileInfo(extension, 0x80, ref shfi, (uint)Marshal.SizeOf(shfi), flags); // 0x80 is FILE_ATTRIBUTE_NORMAL
                if (hImg != IntPtr.Zero && shfi.hIcon != IntPtr.Zero)
                {
                    ImageSource img = Imaging.CreateBitmapSourceFromHIcon(
                        shfi.hIcon,
                        Int32Rect.Empty,
                        BitmapSizeOptions.FromEmptyOptions());
                    
                    DestroyIcon(shfi.hIcon);
                    return img;
                }
            }
            catch { }
            return null;
        }

        /// <summary>
        /// Extracts host domain from a web URL
        /// </summary>
        public static string GetDomain(string url)
        {
            try
            {
                if (!url.StartsWith("http://", StringComparison.OrdinalIgnoreCase) && 
                    !url.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
                {
                    url = "https://" + url;
                }
                var uri = new Uri(url);
                return uri.Host;
            }
            catch
            {
                return "";
            }
        }

        /// <summary>
        /// Downloads the website favicon for a given URL and caches it locally
        /// </summary>
        public static async Task<string?> DownloadFaviconAsync(string url, string cacheDir)
        {
            try
            {
                string domain = GetDomain(url);
                if (string.IsNullOrEmpty(domain)) return null;

                if (!Directory.Exists(cacheDir))
                {
                    Directory.CreateDirectory(cacheDir);
                }

                string cacheFilePath = Path.Combine(cacheDir, $"{domain}.png");
                if (File.Exists(cacheFilePath))
                {
                    return cacheFilePath;
                }

                // Call Google favicon service
                string faviconUrl = $"https://www.google.com/s2/favicons?sz=64&domain={domain}";
                byte[] bytes = await _httpClient.GetByteArrayAsync(faviconUrl);
                await File.WriteAllBytesAsync(cacheFilePath, bytes);

                return cacheFilePath;
            }
            catch
            {
                return null;
            }
        }

        /// <summary>
        /// Enables/disables running the application at Windows startup
        /// </summary>
        public static void SetRunAtStartup(bool run)
        {
            try
            {
                string? appPath = Environment.ProcessPath;
                if (string.IsNullOrEmpty(appPath)) return;

                using (var key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Run", true))
                {
                    if (key != null)
                    {
                        if (run)
                        {
                            key.SetValue("DeskDock", $"\"{appPath}\"");
                        }
                        else
                        {
                            key.DeleteValue("DeskDock", false);
                        }
                    }
                }
            }
            catch { }
        }
    }
}
