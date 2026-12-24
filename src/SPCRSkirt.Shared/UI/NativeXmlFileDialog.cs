using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using SPCRSkirt.Compat;
using SPCRSkirt.Localization;

namespace SPCRSkirt.UI
{
    /// <summary>
    /// comdlg32.dll（<c>GetOpenFileNameW</c> / <c>GetSaveFileNameW</c>）による、Windows 標準の XML ファイル選択・保存ダイアログ。
    /// マネージドの P/Invoke だけで実装し（<c>AllowUnsafeBlocks = false</c>）、.NET 3.5（KK）と .NET 4.6（KKS）の両方で動作する。
    /// ゲームの作業ディレクトリを変えないよう、常に <c>OFN_NOCHANGEDIR</c> を指定する。
    /// </summary>
    internal static class NativeXmlFileDialog
    {
        // パスを受け取るバッファーの文字数（終端の NUL を含む）
        private const int MaxFileChars = 2048;

        // OPENFILENAME.Flags に指定する Win32 定数
        private const int OFN_OVERWRITEPROMPT = 0x00000002;
        private const int OFN_NOCHANGEDIR = 0x00000008;
        private const int OFN_PATHMUSTEXIST = 0x00000800;
        private const int OFN_FILEMUSTEXIST = 0x00001000;
        private const int OFN_EXPLORER = 0x00080000;

        /// <summary>ダイアログの種類欄に使う、NUL 区切り・二重 NUL 終端のフィルター文字列を作る。</summary>
        private static string BuildXmlFilter()
        {
            string xmlDesc = Loc.T("dialog.xml.filterXml", "SPCR Skirt XML (*.xml)").Replace('\0', ' ');
            string allDesc = Loc.T("dialog.xml.filterAll", "All Files (*.*)").Replace('\0', ' ');
            return xmlDesc + "\0*.xml\0" + allDesc + "\0*.*\0\0";
        }

        /// <summary>
        /// Win32 の <c>OPENFILENAMEW</c> 構造体に対応するレイアウト。
        /// フィールドの順序と型はネイティブ側と一致させる必要がある。
        /// </summary>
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

        /// <summary>ファイルを開くダイアログを表示する Win32 API。</summary>
        [DllImport("comdlg32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern bool GetOpenFileNameW(ref OPENFILENAME ofn);

        /// <summary>ファイルを保存するダイアログを表示する Win32 API。</summary>
        [DllImport("comdlg32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern bool GetSaveFileNameW(ref OPENFILENAME ofn);

        /// <summary>呼び出し元スレッドのアクティブウィンドウを取得する Win32 API。</summary>
        [DllImport("user32.dll")]
        private static extern IntPtr GetActiveWindow();

        /// <summary>キャラ名から保存時の既定ファイル名を作る。使えない文字は「_」へ置き換える。</summary>
        /// <param name="charaName">キャラ名。空の場合は共通の既定名を返す。</param>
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

        /// <summary>読み込む XML を選ぶダイアログを表示する。</summary>
        /// <param name="selectedPath">選択されたパス。選択されなかった場合は null。</param>
        /// <param name="errorMessage">例外が発生した場合のメッセージ。それ以外（キャンセルを含む）は null。</param>
        /// <returns>ファイルが選択されたか。</returns>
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

        /// <summary>XML の保存先を選ぶダイアログを表示する。既存ファイルを選んだ場合は上書きの確認を行う。</summary>
        /// <param name="defaultFileName">最初に入力しておくファイル名。</param>
        /// <param name="selectedPath">選択されたパス。選択されなかった場合は null。</param>
        /// <param name="errorMessage">例外が発生した場合のメッセージ。それ以外（キャンセルを含む）は null。</param>
        /// <returns>保存先が選択されたか。</returns>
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

        /// <summary>
        /// 最初に表示するフォルダーを決め、なければ作成する。
        /// 設定済みのフォルダーを使えない場合は既定の出力先、それも使えない場合は空文字列を返す。
        /// </summary>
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
                    // 使えない場合は、下の既定の出力先へ切り替える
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

        /// <summary>選択されたファイルのフォルダーを、次回の初期フォルダーとして設定へ保存する。</summary>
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
                // 設定の書き込みに失敗しても無視する
            }
        }

        /// <summary>開く・保存に共通のダイアログ処理。パス受け取り用のアンマネージドメモリは必ず解放する。</summary>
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
