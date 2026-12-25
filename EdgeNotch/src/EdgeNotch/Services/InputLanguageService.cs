using System;
using System.Globalization;
using System.Windows.Threading;
using EdgeNotch.Interop;

namespace EdgeNotch.Services
{
    /// <summary>
    /// Tracks the current input language so the dock can show the same ENG/JPN indicator
    /// the real taskbar does. The layout is per-thread, so this follows the foreground
    /// window rather than reporting one global value.
    /// </summary>
    public sealed class InputLanguageService : IDisposable
    {
        private const int LangJapanese = 0x11;
        private const int LangChinese = 0x04;
        private const int LangKorean = 0x12;

        private readonly DispatcherTimer _poll;

        public string Abbreviation { get; private set; } = "";
        public string LanguageName { get; private set; } = "";

        /// <summary>
        /// The IME conversion-mode character the taskbar shows next to the language code
        /// for CJK layouts (あ / ア / 中 / 英 / A). Empty for non-IME languages.
        /// </summary>
        public string ImeMode { get; private set; } = "";

        /// <summary>True when the current layout is native-input mode rather than alphanumeric.</summary>
        public bool ImeNative { get; private set; }

        /// <summary>Windows only shows the indicator when more than one layout is installed.</summary>
        public bool HasMultipleLayouts { get; private set; }

        public event EventHandler? Updated;

        public InputLanguageService()
        {
            _poll = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
            _poll.Tick += (_, _) => Refresh();
        }

        public void Start()
        {
            Refresh();
            _poll.Start();
        }

        public void Refresh()
        {
            try
            {
                HasMultipleLayouts = NativeMethods.GetKeyboardLayoutList(0, Array.Empty<IntPtr>()) > 1;

                var fg = NativeMethods.GetForegroundWindow();
                uint tid = fg != IntPtr.Zero ? NativeMethods.GetWindowThreadProcessId(fg, out _) : 0;

                var hkl = NativeMethods.GetKeyboardLayout(tid);
                int langId = (int)(hkl.ToInt64() & 0xFFFF);
                if (langId == 0) return;

                var ci = new CultureInfo(langId);
                var abbrev = Abbreviate(ci);
                var (ime, native) = ReadImeMode(fg, langId);

                if (abbrev == Abbreviation && ime == ImeMode && native == ImeNative) return;

                Abbreviation = abbrev;
                LanguageName = ci.EnglishName;
                ImeMode = ime;
                ImeNative = native;
                Updated?.Invoke(this, EventArgs.Empty);
            }
            catch { /* an unmapped LANGID just leaves the previous value in place */ }
        }

        /// <summary>
        /// Reads the IME's conversion mode for the foreground window and maps it to the
        /// character Windows itself shows. Only CJK layouts have one.
        /// </summary>
        private static (string Text, bool Native) ReadImeMode(IntPtr fg, int langId)
        {
            int primary = langId & 0x3FF;
            if (primary is not (LangJapanese or LangChinese or LangKorean)) return ("", false);
            if (fg == IntPtr.Zero) return ("", false);

            var ime = NativeMethods.ImmGetDefaultIMEWnd(fg);
            if (ime == IntPtr.Zero) return ("", false);

            if (!TryImeQuery(ime, NativeMethods.IMC_GETOPENSTATUS, out var open)) return ("", false);
            if (!TryImeQuery(ime, NativeMethods.IMC_GETCONVERSIONMODE, out var conv)) return ("", false);

            bool isOpen = open != 0;
            bool native = isOpen && (conv & NativeMethods.IME_CMODE_NATIVE) != 0;

            return primary switch
            {
                LangJapanese => (!native ? "A"
                    : (conv & NativeMethods.IME_CMODE_KATAKANA) != 0 ? "ア"  // ア
                    : "あ", native),                                          // あ
                LangChinese => (native ? "中" : "英", native),             // 中 / 英
                LangKorean => (native ? "한" : "A", native),                   // 한
                _ => ("", false)
            };
        }

        private static bool TryImeQuery(IntPtr ime, int command, out int value)
        {
            value = 0;
            var ok = NativeMethods.SendMessageTimeout(ime, NativeMethods.WM_IME_CONTROL,
                new IntPtr(command), IntPtr.Zero, NativeMethods.SMTO_ABORTIFHUNG, 120, out var result);
            if (ok == IntPtr.Zero) return false;
            value = result.ToInt32();
            return true;
        }

        /// <summary>
        /// Flips the foreground window's IME between native input (pinyin / kana) and
        /// alphanumeric -- the 中⇄英 and あ⇄A toggle.
        /// </summary>
        public void ToggleImeMode()
        {
            try
            {
                var fg = NativeMethods.GetForegroundWindow();
                if (fg == IntPtr.Zero) return;

                var ime = NativeMethods.ImmGetDefaultIMEWnd(fg);
                if (ime == IntPtr.Zero) return;

                if (!TryImeQuery(ime, NativeMethods.IMC_GETCONVERSIONMODE, out var conv)) return;
                if (!TryImeQuery(ime, NativeMethods.IMC_GETOPENSTATUS, out var open)) return;

                // A closed IME still reports the native bit set, so "is it actually in native
                // input right now" has to account for the open state as well -- otherwise
                // clicking "A" would clear a bit that is already not in effect and stay on "A".
                bool native = open != 0 && (conv & NativeMethods.IME_CMODE_NATIVE) != 0;

                if (native)
                {
                    ImeSet(ime, NativeMethods.IMC_SETCONVERSIONMODE, conv & ~NativeMethods.IME_CMODE_NATIVE);
                }
                else
                {
                    if (open == 0) ImeSet(ime, NativeMethods.IMC_SETOPENSTATUS, 1);
                    ImeSet(ime, NativeMethods.IMC_SETCONVERSIONMODE, conv | NativeMethods.IME_CMODE_NATIVE);
                }

                Refresh();
            }
            catch { }
        }

        private static void ImeSet(IntPtr ime, int command, int value)
            => NativeMethods.SendMessageTimeout(ime, NativeMethods.WM_IME_CONTROL,
                new IntPtr(command), new IntPtr(value), NativeMethods.SMTO_ABORTIFHUNG, 200, out _);

        /// <summary>
        /// Matches the abbreviations Windows itself displays: the ISO 639-2 code is right
        /// for most languages (ENG, JPN), but Chinese uses Windows' own CHS/CHT codes
        /// rather than the ISO "zho".
        /// </summary>
        private static string Abbreviate(CultureInfo ci)
        {
            var iso = ci.ThreeLetterISOLanguageName;
            if (iso.Equals("zho", StringComparison.OrdinalIgnoreCase))
                return ci.ThreeLetterWindowsLanguageName.ToUpperInvariant();
            return iso.ToUpperInvariant();
        }

        public void Dispose() => _poll.Stop();
    }
}
