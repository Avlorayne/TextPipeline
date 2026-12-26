using UnityEngine;

namespace TextPipeline.Samples
{
    /// <summary>示例界面的统一视觉配色与布局尺寸常量。</summary>
    internal static class DemoTheme
    {
        public static readonly Color Background = Hex("#0B1120");
        public static readonly Color Surface = Hex("#111A2E");
        public static readonly Color Card = Hex("#162238");
        public static readonly Color CardAlt = Hex("#1A2944");
        public static readonly Color Stage = Hex("#0D1526");
        public static readonly Color InputBg = Hex("#09101D");
        public static readonly Color Border = Hex("#24344F");

        public static readonly Color TextPrimary = Hex("#F1F5F9");
        public static readonly Color TextSecondary = Hex("#94A3B8");
        public static readonly Color TextMuted = Hex("#64748B");

        public static readonly Color Accent = Hex("#38BDF8");
        public static readonly Color AccentSoft = Hex("#164E63");
        public static readonly Color AccentText = Hex("#E0F2FE");

        public static readonly Color ButtonBg = Hex("#1E3A5F");
        public static readonly Color ButtonHover = Hex("#254A78");
        public static readonly Color ButtonActive = Hex("#0284C7");

        public static readonly Color BadgeUGUI = Hex("#0E7490");
        public static readonly Color BadgePipeline = Hex("#4338CA");
        public static readonly Color BadgeSync = Hex("#047857");
        public static readonly Color BadgeWarn = Hex("#B45309");
        public static readonly Color BadgeError = Hex("#BE123C");

        public static readonly Color TraceText = Hex("#CBD5E1");
        public static readonly Color SuccessText = Hex("#5EEAD4");
        public static readonly Color WarnText = Hex("#FCD34D");
        public static readonly Color ErrorText = Hex("#FDA4AF");

        public const float OuterPadding = 12f;
        public const float Gap = 12f;
        public const float HeaderHeight = 58f;
        public const float SidebarWidth = 196f;
        public const float TraceDrawerWidth = 300f;

        private static Color Hex(string hex)
        {
            return ColorUtility.TryParseHtmlString(hex, out var color) ? color : Color.white;
        }
    }
}
