using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using SPCRSkirt.Compat;
using SPCRSkirt.Localization;

namespace SPCRSkirt.UI
{
    /// <summary>
    /// Native Windows Open / Save XML file dialogs via comdlg32.dll (GetOpenFileNameW / GetSaveFileNameW).
    /// Safe managed P/Invoke (AllowUnsafeBlocks = false) compatible with both .NET 3.5 (KK) and .NET 4.6 (KKS).
    /// Always sets OFN_NOCHANGEDIR so the game's working directory is never altered.
    /// </summary>
    internal static class NativeXmlFileDialog
    {
        private const int MaxFileChars = 2048;

        private const int OFN_OVERWRITEPROMPT = 0x00000002;
        private const int OFN_NOCHANGEDIR = 0x00000008;
        private const int OFN_PATHMUSTEXIST = 0x00000800;
        private const int OFN_FILEMUSTEXIST = 0x00001000;
        private const int OFN_EXPLORER = 0x00080000;

        private static string BuildXmlFilter()
        {
            string xmlDesc = Loc.T("dialog.xml.filterXml", "SPCR Skirt XML (*.xml)").Replace('\0', ' ');
            string allDesc = Loc.T("dialog.xml.filterAll", "All Files (*.*)").Replace('\0', ' ');
            return xmlDesc + "\0*.xml\0" + allDesc + "\0*.*\0\0";
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct OPENFILENAME
        {
            public int lStructSize;
            public IntPtr hwndOwner;
            public IntPtr hInstance;
            [MarshalAs(UnmanagedType.LPWStr)]
            public string lpstrFilter;
            public IntPtr lpstrCustomFilter;
            public int nMaxCustFilter;
            public int nFilterIndex;
            public IntPtr lpstrFile;
            public int nMaxFile;
            public IntPtr lpstrFileTitle;
            public int nMaxFileTitle;
            [MarshalAs(UnmanagedType.LPWStr)]
            public string lpstrInitialDir;
            [MarshalAs(UnmanagedType.LPWStr)]
            public string lpstrTitle;
            public int Flags;
            public short nFileOffset;
            public short nFileExtension;
            [MarshalAs(UnmanagedType.LPWStr)]
            public string lpstrDefExt;
            public IntPtr lCustData;
            public IntPtr lpfnHook;
            [MarshalAs(UnmanagedType.LPWStr)]
            public string lpTemplateName;
            public IntPtr pvReserved;
            public int dwReserved;
            public int FlagsEx;
        }

        [DllImport("comdlg32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern bool GetOpenFileNameW(ref OPENFILENAME ofn);

        [DllImport("comdlg32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern bool GetSaveFileNameW(ref OPENFILENAME ofn);

        [DllImport("user32.dll")]
        private static extern IntPtr GetActiveWindow();

        public static string BuildDefaultSaveFileName(string charaName)
        {
            if (CompatString.IsNullOrWhiteSpace(charaName))
            {
                return "skirt_config.xml";
            }

            char[] invalid = Path.GetInvalidFileNameChars();
            string trimmed = charaName.Trim();
            var sb = new StringBuilder(trimmed.Length + 10);
            for (int i = 0; i < trimmed.Length; i++)
            {
                char c = trimmed[i];
                if (Array.IndexOf(invalid, c) >= 0) sb.Append('_');
                else sb.Append(c);
            }

            string safe = sb.ToString().Trim();
            if (string.IsNullOrEmpty(safe)) return "skirt_config.xml";
            return safe + "_skirt.xml";
        }

        public static bool OpenXml(out string selectedPath, out string errorMessage)
        {
            return ShowDialog(
                isSave: false,
                defaultFileName: string.Empty,
                title: Loc.T("dialog.xml.importTitle", "Import SPCR Skirt XML"),
                flags: OFN_EXPLORER | OFN_FILEMUSTEXIST | OFN_PATHMUSTEXIST | OFN_NOCHANGEDIR,
                selectedPath: out selectedPath,
                errorMessage: out errorMessage);
        }

        public static bool SaveXml(string defaultFileName, out string selectedPath, out string errorMessage)
        {
            return ShowDialog(
                isSave: true,
                defaultFileName: defaultFileName,
                title: Loc.T("dialog.xml.exportTitle", "Export SPCR Skirt XML"),
                flags: OFN_EXPLORER | OFN_OVERWRITEPROMPT | OFN_PATHMUSTEXIST | OFN_NOCHANGEDIR,
                selectedPath: out selectedPath,
                errorMessage: out errorMessage);
        }

        private static string ResolveInitialDirectory()
        {
            string candidate = SpcrSkirtPlugin.ExportDirectory != null
                ? SpcrSkirtPlugin.ExportDirectory.Value
                : null;

            if (!CompatString.IsNullOrWhiteSpace(candidate))
            {
                try
                {
                    string full = Path.GetFullPath(candidate.Trim());
                    Directory.CreateDirectory(full);
                    return full;
                }
                catch
                {
                    // Fall back to default export directory below.
                }
            }

            try
            {
                string fallback = Path.GetFullPath(SpcrSkirtPlugin.DefaultExportDirectory);
                Directory.CreateDirectory(fallback);
                return fallback;
            }
            catch
            {
                return string.Empty;
            }
        }

        private static void RememberDirectory(string filePath)
        {
            if (SpcrSkirtPlugin.ExportDirectory == null || string.IsNullOrEmpty(filePath)) return;
            try
            {
                string dir = Path.GetDirectoryName(filePath);
                if (!string.IsNullOrEmpty(dir))
                {
                    SpcrSkirtPlugin.ExportDirectory.Value = dir;
                }
            }
            catch
            {
                // Ignore config write failures.
            }
        }

        private static bool ShowDialog(
            bool isSave,
            string defaultFileName,
            string title,
            int flags,
            out string selectedPath,
            out string errorMessage)
        {
            selectedPath = null;
            errorMessage = null;

            IntPtr fileBuf = IntPtr.Zero;
            try
            {
                int byteCount = MaxFileChars * 2;
                fileBuf = Marshal.AllocHGlobal(byteCount);
                byte[] zeroBytes = new byte[byteCount];
                if (!string.IsNullOrEmpty(defaultFileName))
                {
                    byte[] nameBytes = Encoding.Unicode.GetBytes(defaultFileName);
                    int copyLen = Math.Min(nameBytes.Length, byteCount - 2);
                    Buffer.BlockCopy(nameBytes, 0, zeroBytes, 0, copyLen);
                }
                Marshal.Copy(zeroBytes, 0, fileBuf, byteCount);

                var ofn = new OPENFILENAME
                {
                    lStructSize = Marshal.SizeOf(typeof(OPENFILENAME)),
                    hwndOwner = GetActiveWindow(),
                    lpstrFilter = BuildXmlFilter(),
                    nFilterIndex = 1,
                    lpstrFile = fileBuf,
                    nMaxFile = MaxFileChars,
                    lpstrInitialDir = ResolveInitialDirectory(),
                    lpstrTitle = title,
                    Flags = flags,
                    lpstrDefExt = "xml"
                };

                bool ok = isSave ? GetSaveFileNameW(ref ofn) : GetOpenFileNameW(ref ofn);
                if (!ok)
                {
                    return false;
                }

                string path = Marshal.PtrToStringUni(fileBuf);
                if (CompatString.IsNullOrWhiteSpace(path))
                {
                    return false;
                }

                selectedPath = path.Trim();
                RememberDirectory(selectedPath);
                return true;
            }
            catch (Exception ex)
            {
                errorMessage = ex.Message;
                SpcrSkirtPlugin.Log?.LogError($"[UI] Native XML dialog failed: {ex.Message}");
                return false;
            }
            finally
            {
                if (fileBuf != IntPtr.Zero)
                {
                    Marshal.FreeHGlobal(fileBuf);
                }
            }
        }
    }
}
