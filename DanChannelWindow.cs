// DanChannelWindow.cs - Dan Channel GUI window v1.2 (.NET Framework 4.7.2, WinForms)
// النافذة تعرض وترسل فقط؛ لا تنفذ أي أمر أبدًا. التنفيذ الوحيد هو DanChannel.ps1.
// التوكن يُفك في الذاكرة فقط (DPAPI CurrentUser) ولا يُكتب ولا يُسجل ولا يُعرض.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Net;
using System.Reflection;
using System.Runtime.Versioning;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Web.Script.Serialization;
using System.Windows.Forms;

[assembly: TargetFramework(".NETFramework,Version=v4.7.2")]
[assembly: AssemblyTitle("Dan Channel Window")]
[assembly: AssemblyProduct("Dan Channel")]
[assembly: AssemblyVersion("1.2.0.0")]
[assembly: AssemblyFileVersion("1.2.0.0")]

namespace DanChannelWindow
{
    // سجل أخطاء النافذة: ملف محدود بجوار exe، لا توكن فيه أبدًا
    internal static class ErrorLog
    {
        private const long MaxBytes = 256 * 1024;
        private static readonly object Gate = new object();

        public static void Write(string source, Exception ex)
        {
            try
            {
                lock (Gate)
                {
                    string path = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "window-errors.log");
                    FileInfo info = new FileInfo(path);
                    if (info.Exists && info.Length > MaxBytes)
                        File.Delete(path); // تدوير بسيط: بداية جديدة عند تجاوز الحد
                    string message = ex == null ? "" : ex.Message;
                    // تنقية دفاعية: لا ترويسة Authorization ولا Bearer في السجل
                    message = Regex.Replace(message, "Bearer\\s+\\S+", "Bearer [محذوف]");
                    string line = DateTime.UtcNow.ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture) +
                        " [" + source + "] " + (ex == null ? "" : ex.GetType().FullName) +
                        ": " + message + "\r\n" +
                        (ex == null || ex.StackTrace == null ? "" : ex.StackTrace + "\r\n");
                    File.AppendAllText(path, line, new UTF8Encoding(false));
                }
            }
            catch (Exception logEx)
            {
                System.Diagnostics.Debug.WriteLine(logEx.Message);
            }
        }

        // سطر معلومات مرحلة (اتصال): لا توكن ولا ترويسات ولا جسم طلب أبدًا،
        // وتنقية Bearer دفاعية كما في Write.
        public static void WriteInfo(string source, string message)
        {
            try
            {
                lock (Gate)
                {
                    string path = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "window-errors.log");
                    FileInfo info = new FileInfo(path);
                    if (info.Exists && info.Length > MaxBytes)
                        File.Delete(path);
                    string safe = Regex.Replace(message == null ? "" : message,
                        "Bearer\\s+\\S+", "Bearer [محذوف]");
                    string line = DateTime.UtcNow.ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture) +
                        " [" + source + "] " + safe + "\r\n";
                    File.AppendAllText(path, line, new UTF8Encoding(false));
                }
            }
            catch (Exception logEx)
            {
                System.Diagnostics.Debug.WriteLine(logEx.Message);
            }
        }
    }

    internal static class Program
    {
        [STAThread]
        private static void Main(string[] args)
        {
            // وضع عرض تجريبي اختياري: --demo / --demo-light / --demo-dark /
            // --demo-empty (فاتح، حالة فارغة) أو DAN_CHANNEL_DEMO=light|dark|empty|1.
            // بلا توكن ولا شبكة ولا إرسال.
            bool demo = false;
            bool demoDark = false;
            bool demoEmpty = false;
            string demoVariant = ""; // code/attachment/longpath/mixed/hover/focus/bottom
            string demoEnv = Environment.GetEnvironmentVariable("DAN_CHANNEL_DEMO");
            if (!string.IsNullOrEmpty(demoEnv))
            {
                string v = demoEnv.Trim().ToLowerInvariant();
                if (v == "1" || v == "light") demo = true;
                else if (v == "dark") { demo = true; demoDark = true; }
                else if (v == "empty") { demo = true; demoEmpty = true; }
            }
            if (args != null)
            {
                foreach (string arg in args)
                {
                    string a = (arg == null ? "" : arg.Trim().ToLowerInvariant());
                    if (a == "--demo" || a == "--demo-light") { demo = true; demoDark = false; }
                    else if (a == "--demo-dark") { demo = true; demoDark = true; }
                    else if (a == "--demo-empty") { demo = true; demoDark = false; demoEmpty = true; }
                    else if (a.StartsWith("--demo-"))
                    {
                        // حالات عرض إضافية للمختبر: نفس ضمانات العرض
                        // (لا توكن/شبكة/تنفيذ/إرسال) وموسومة تجريبية
                        string v = a.Substring(7);
                        if (v.StartsWith("dark-")) { demoDark = true; v = v.Substring(5); }
                        if (v == "code" || v == "attachment" || v == "longpath" ||
                            v == "mixed" || v == "hover" || v == "focus" || v == "bottom")
                        { demo = true; demoVariant = v; }
                    }
                }
            }
            // GitHub يتطلب TLS 1.2 صراحة
            ServicePointManager.SecurityProtocol = SecurityProtocolType.Tls12;
            // لا انتظار 100-continue (يعلّق POST على بعض المسارات)،
            // وحد اتصالات لا يخنق الاستطلاع المتسلسل (الافتراضي 2).
            ServicePointManager.Expect100Continue = false;
            if (ServicePointManager.DefaultConnectionLimit < 4)
                ServicePointManager.DefaultConnectionLimit = 4;
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
            Application.ThreadException += delegate(object sender, ThreadExceptionEventArgs e)
            {
                ErrorLog.Write("ThreadException", e.Exception);
                MessageBox.Show(
                    "حدث خطأ غير متوقع في النافذة وسُجل في window-errors.log بجوارها.\r\n" +
                    "النافذة ستحاول الاستمرار؛ النواة تعمل مستقلة ولا تتأثر.\r\n" +
                    (e.Exception == null ? "" : e.Exception.Message),
                    "قناة دان — خطأ", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            };
            AppDomain.CurrentDomain.UnhandledException += delegate(object sender, UnhandledExceptionEventArgs e)
            {
                Exception ex = e.ExceptionObject as Exception;
                ErrorLog.Write("UnhandledException", ex);
                MessageBox.Show(
                    "حدث خطأ جسيم في النافذة وسُجل في window-errors.log بجوارها.\r\n" +
                    "أعد فتح النافذة؛ النواة تعمل مستقلة ولا تتأثر.",
                    "قناة دان — خطأ", MessageBoxButtons.OK, MessageBoxIcon.Error);
            };

            // نسخة واحدة فقط: نافذتان تتنازعان ملفات النبض ورد الموافقة
            bool createdNew;
            using (Mutex mutex = new Mutex(true, demo ? "Local\\DanChannelWindowDemo" : "Local\\DanChannelWindow", out createdNew))
            {
                if (!createdNew)
                {
                    MessageBox.Show(
                        "نافذة Dan Channel مفتوحة بالفعل.\r\n" +
                        "نسخة واحدة فقط مسموحة حتى لا تتنازع النسخ ملفات النبض ورد الموافقة.",
                        "قناة دان", MessageBoxButtons.OK, MessageBoxIcon.Information);
                    return;
                }
                try
                {
                    Application.Run(new MainForm(demo, demoDark, demoEmpty, demoVariant));
                }
                finally
                {
                    mutex.ReleaseMutex();
                }
            }
        }
    }

    internal sealed class CommentModel
    {
        public long Id;
        public string Body = "";
        public string CreatedAt = "";
        public string Author = "";
    }

    internal sealed class IssueModel
    {
        public long Id;
        public long Number;
        public string Title = "";
        public string Body = "";
        public string State = "";
        public string CreatedAt = "";
        public string UpdatedAt = "";
        public int CommentsCount;
        public string Author = "";
        public List<CommentModel> Comments = new List<CommentModel>();
    }

    internal sealed class GitHubException : InvalidOperationException
    {
        public int StatusCode;
        public int RetryAfterSeconds;
        public GitHubException(string message, int statusCode, int retryAfterSeconds)
            : base(message)
        {
            StatusCode = statusCode;
            RetryAfterSeconds = retryAfterSeconds;
        }
    }

    internal sealed class GitHubResult
    {
        public string Body = "";
        public int StatusCode;
        public string ETag = "";
        public bool NotModified;
    }

    // أدوات JSON فوق JavaScriptSerializer (بلا مكتبات خارجية)
    internal static class JsonUtil
    {
        public static JavaScriptSerializer Create()
        {
            JavaScriptSerializer s = new JavaScriptSerializer();
            s.MaxJsonLength = 4 * 1024 * 1024; // سقف ~4MB: رد أكبر من ذلك مرفوض لا يُفك
            return s;
        }

        public static Dictionary<string, object> AsObject(object value)
        {
            return value as Dictionary<string, object>;
        }

        public static string GetString(Dictionary<string, object> obj, string key)
        {
            if (obj == null) return "";
            object v;
            if (!obj.TryGetValue(key, out v) || v == null) return "";
            return Convert.ToString(v, CultureInfo.InvariantCulture);
        }

        public static long GetLong(Dictionary<string, object> obj, string key)
        {
            if (obj == null) return 0;
            object v;
            if (!obj.TryGetValue(key, out v) || v == null) return 0;
            try { return Convert.ToInt64(v, CultureInfo.InvariantCulture); }
            catch (Exception) { return 0; }
        }

        public static object GetValue(Dictionary<string, object> obj, string key)
        {
            if (obj == null) return null;
            object v;
            if (!obj.TryGetValue(key, out v)) return null;
            return v;
        }
    }

    // حاويات بلا تركيب (WS_EX_COMPOSITED): TableLayoutPanel/SplitContainer
    // يفعّلان DoubleBuffered افتراضيًا فيرسم ويندوز خطًا رماديًا حادًا
    // أعلى/يسار كل عنصر فرعي داخل جدول (بطاقات/مؤلف/أزرار موافقة/سمة)،
    // بينما رقائق FlowLayoutPanel نظيفة. الحل الجذري إلغاء التركيب من
    // كل حاوية وعنصر مخصص، لا إعادة تلوين الخط.
    internal sealed class PlainTable : TableLayoutPanel
    {
        public PlainTable() { DoubleBuffered = false; }
    }
    internal sealed class PlainFlow : FlowLayoutPanel
    {
        public PlainFlow() { DoubleBuffered = false; }
    }
    internal sealed class PlainPanel : Panel
    {
        public PlainPanel() { DoubleBuffered = false; }
    }
    internal sealed class PlainSplit : SplitContainer
    {
        public PlainSplit() { DoubleBuffered = false; }
    }

    // ملصق ملفوف مرسوم يدويًا سطرًا سطرًا: ارتفاع سطر عربي >= 1.5em
    // (Font.Height نحو 1.23em في Segoe UI، فالمعامل 1.22 يبلغ 1.5em)،
    // والقياس والرسم من نفس تقسيم الأسطر فلا قصّ ولا اختلاف ارتفاع.
    internal sealed class WrappedLabel : Label
    {
        public int Inset = 20;
        // قيمة لاتينية معزولة (مستودع/مسار): رسم وقياس LTR محاذاة يسارًا،
        // والتسمية العربية في عمود مستقل يمينًا فلا خلط bidi في سطر واحد
        public bool LtrValue = false;
        // سطر واحد بنقاط حذف عند الطرف المنطقي (مسارات الشريط الجانبي):
        // لا قصّ صامت ولا فيض خارج البطاقة
        public bool EllipsisSingleLine = false;
        public Color SurfaceColor = Color.Empty; // سطح ما تحتها من التوكنات
        private string _cachedText = null;
        private int _cachedWidth = -1;
        private float _cachedFontSize = -1f;
        private bool _cachedLtr = false;
        private List<string> _cachedLines = null;

        public WrappedLabel()
        {
            SetStyle(ControlStyles.SupportsTransparentBackColor |
                ControlStyles.UserPaint |
                ControlStyles.AllPaintingInWmPaint | ControlStyles.ResizeRedraw, true);
            DoubleBuffered = false; // إلغاء أي تركيب ضبطه الأساس
            SetStyle(ControlStyles.AllPaintingInWmPaint, true);
            BackColor = Color.Transparent;
        }

        public int LineHeight
        {
            get { return (int)Math.Ceiling(Font.Height * 1.22f); }
        }

        private TextFormatFlags LineFlags
        {
            get
            {
                return LtrValue
                    ? TextFormatFlags.Left | TextFormatFlags.NoPrefix |
                        TextFormatFlags.NoPadding
                    : TextFormatFlags.RightToLeft | TextFormatFlags.Right |
                        TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding;
            }
        }

        private int MeasureWidth(string text)
        {
            return TextRenderer.MeasureText(text, Font,
                new Size(int.MaxValue, int.MaxValue), LineFlags).Width;
        }

        // أسطر العرض بعرض معطى: كلمات أولًا، والرمز الطويل بلا مسافات
        // (مسار/JSON) يُكسر حروفًا حتى لا يتجاوز البطاقة أبدًا
        public List<string> DisplayLines(int width)
        {
            if (width < 40) width = 40;
            // ذاكرة أسطر: القياس يُطلب كل نبضة عدّ/تخطيط، ونص الموافقة
            // قد يبلغ 4000 حرف فلا يُعاد تقسيمه إلا عند تغير فعلي
            if (_cachedLines != null && _cachedWidth == width &&
                _cachedFontSize == Font.Size && _cachedText == Text &&
                _cachedLtr == LtrValue)
                return _cachedLines;
            List<string> lines = new List<string>();
            string text = Text == null ? "" : Text;
            if (EllipsisSingleLine)
            {
                string one = text.Replace("\r\n", " ").Replace("\r", " ").Replace("\n", " ");
                if (MeasureWidth(one) > width)
                {
                    string ell = "\u2026";
                    int lo = 0, hi = one.Length, fit = 0;
                    while (lo <= hi)
                    {
                        int mid = (lo + hi) / 2;
                        if (MeasureWidth(one.Substring(0, mid) + ell) <= width)
                        { fit = mid; lo = mid + 1; }
                        else hi = mid - 1;
                    }
                    one = one.Substring(0, fit) + ell;
                }
                lines.Add(one);
                _cachedText = Text; _cachedWidth = width;
                _cachedFontSize = Font.Size; _cachedLtr = LtrValue;
                _cachedLines = lines;
                return lines;
            }
            string[] paragraphs = text.Replace("\r\n", "\n").Replace("\r", "\n").Split('\n');
            foreach (string paragraph in paragraphs)
            {
                if (paragraph.Length == 0) { lines.Add(""); continue; }
                string current = "";
                string[] words = paragraph.Split(' ');
                foreach (string word in words)
                {
                    string candidate = current.Length == 0 ? word : current + " " + word;
                    if (MeasureWidth(candidate) <= width) { current = candidate; continue; }
                    if (current.Length > 0) { lines.Add(current); current = ""; }
                    string rest = word;
                    while (rest.Length > 0 && MeasureWidth(rest) > width)
                    {
                        int lo = 1, hi = rest.Length, fit = 1;
                        while (lo <= hi)
                        {
                            int mid = (lo + hi) / 2;
                            if (MeasureWidth(rest.Substring(0, mid)) <= width)
                            { fit = mid; lo = mid + 1; }
                            else hi = mid - 1;
                        }
                        lines.Add(rest.Substring(0, fit));
                        rest = rest.Substring(fit);
                    }
                    current = rest;
                }
                lines.Add(current);
            }
            if (lines.Count == 0) lines.Add("");
            _cachedText = Text;
            _cachedWidth = width;
            _cachedFontSize = Font.Size;
            _cachedLtr = LtrValue;
            _cachedLines = lines;
            return lines;
        }

        public int MeasureWrappedHeight(int width)
        {
            return DisplayLines(width).Count * LineHeight;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            // مسح أولًا بلون سطح الأب الفعلي: لا هالات ولا شظايا
            // حروف من مواضع/نصوص سابقة عند الحواف
            Color clear = !SurfaceColor.IsEmpty ? SurfaceColor : Ui.ParentFill(this);
            using (SolidBrush bg = new SolidBrush(clear))
                e.Graphics.FillRectangle(bg, ClientRectangle);
            int width = Width - Padding.Left - Padding.Right;
            if (width < 40) width = 40;
            List<string> lines = DisplayLines(width);
            int y = Padding.Top;
            for (int i = 0; i < lines.Count; i++)
            {
                if (lines[i].Length > 0)
                    TextRenderer.DrawText(e.Graphics, lines[i], Font,
                        new Rectangle(Padding.Left, y, width, LineHeight),
                        ForeColor, LineFlags);
                y += LineHeight;
            }
        }
    }


    // مقياس DPI: الأبعاد المرسومة بالبكسل تُضرب في DpiX/96 مرة واحدة عند
    // البدء (عند 96dpi العامل 1 فلا تغيير). الخطوط بالنقطة تتدرج أصلًا.
    // ملحوظة غير مثبتة على الجهاز: بلا بيان DPI-awareness قد يبلّغ ويندوز
    // 96 دائمًا ويكبّر النافذة نقطيًا، فهذا تحسين لا ضمان.
    internal static class Ui
    {
        public static float Factor = 1f;
        public static void Init()
        {
            try
            {
                using (Graphics g = Graphics.FromHwnd(IntPtr.Zero))
                {
                    Factor = g.DpiX / 96f;
                }
            }
            catch (Exception ex) { System.Diagnostics.Debug.WriteLine(ex.Message); Factor = 1f; }
            if (Factor < 0.75f) Factor = 0.75f;
            if (Factor > 2.5f) Factor = 2.5f;
        }
        public static int S(int value) { return (int)Math.Round(value * Factor); }

        // لون تعبئة الأب الفعلي لعنصر ابن: بطاقة RoundedPanel تعبئتها
        // FillColor (لا BackColor)، والحاويات الشفافة تُتخطى صعودًا.
        // مسح كل عنصر مخصص بهذا اللون أولًا يقتل الهالات خلف الأزرار
        // المستديرة وشظايا الخطوط عند حواف البطاقات.
        public static Color ParentFill(Control control)
        {
            Control p = control == null ? null : control.Parent;
            while (p != null)
            {
                RoundedPanel card = p as RoundedPanel;
                if (card != null && !card.FillColor.IsEmpty) return card.FillColor;
                if (p.BackColor != Color.Transparent && !p.BackColor.IsEmpty)
                    return p.BackColor;
                p = p.Parent;
            }
            return control == null || control.BackColor == Color.Transparent
                ? SystemColors.Window : control.BackColor;
        }
    }

    // نص إرشادي مرسوم يدويًا فوق حقل الإدخال (لا ابن له): ابن الحقل
    // المعطّل في العرض كان يُرسم رماديًا باهتًا لا يُقرأ في الغامق.
    // رسم بـ TextRenderer وأعلام RTL صريحة وبلا نقاط حذف ملتبسة الاتجاه.
    internal sealed class PlaceholderControl : Control
    {
        public bool RtlText = true;
        public Color FillColor = Color.Empty;
        public PlaceholderControl()
        {
            RightToLeft = RightToLeft.No;
            SetStyle(ControlStyles.AllPaintingInWmPaint |
                ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
            DoubleBuffered = false;
            SetStyle(ControlStyles.AllPaintingInWmPaint, true);
            AccessibleRole = AccessibleRole.StaticText;
        }
        protected override void OnPaint(PaintEventArgs e)
        {
            Color fill = FillColor.IsEmpty ? Ui.ParentFill(this) : FillColor;
            using (SolidBrush bg = new SolidBrush(fill))
                e.Graphics.FillRectangle(bg, ClientRectangle);
            if (Text.Length == 0) return;
            TextFormatFlags flags = TextFormatFlags.VerticalCenter |
                TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding |
                (RtlText
                    ? TextFormatFlags.RightToLeft | TextFormatFlags.Right
                    : TextFormatFlags.Left);
            TextRenderer.DrawText(e.Graphics, Text, Font,
                new Rectangle(16, 0, Math.Max(40, Width - 32), Height),
                ForeColor, flags);
        }
    }

    // ---------- توكنات التصميم (حكم Claude 29 ديسمبر 2026) ----------
    // المصدر الوحيد للألوان في الملف كله: لا لون مكتوب في كود الرسم،
    // والأسماء القديمة أسماء مستعارة لنفس القيم حتى لا تتغير مواقع النداء.
    // فاتح/غامق: خلفية محادثة #F7F9FD/#0E1424، جانبي #F0F4FC/#111A2E،
    // سطح #FFFFFF/#18233A، نغمي #EEF3FC/#1E2A45، حدود #E1E8F5/#2A3756،
    // نص #0B1B45/#E8EEFC، ثانوي #56658A/#9DABC9، أساسي #0B62E0/#5B9BFF،
    // على الأساسي #FFFFFF/#06152F، فقاعتي #CFE1FF/#1F3F73،
    // طرفية جسم #061530/#080D19 رأس #0A2A5C/#101C36 نص #E6EDF8
    // موجّه #5CC8FF نجاح #4ADE80، تحذير خلفية/نص #FFEBC2/#7A4300
    // غامق #3A2C10/#FFD68A حدود #F3D38A/#6B5220،
    // نجاح #0B7A48/#4ADE80، خطر #C93434/#FF8A80، ظل #1B3A75.
    // جولة 5 (تباين مقاس WCAG): جانبي فاتح #E9EFF9 مقابل محادثة
    // #F7F9FD (نص 14.46/ثانوي 5.02 على الجانبي، 15.85/5.50 على
    // المحادثة)، غامق محادثة #0B1120/جانبي #141E33 (نص 16.20/14.30،
    // ثانوي 8.16/7.21). قرص الهوية أبيض على #0B62E0=5.47 و#073A7D=
    // 10.99 فاتحًا، وعلى #2F74D6=4.58 و#173F7A غامقًا. بيانات رأس
    // الطرفية #A8BCDD على #0A2A5C=7.27 و#101C36=8.78.
    internal sealed class MaterialTokens
    {
        public bool IsDark;
        public Color ChatBg;
        public Color SidebarBg;
        public Color Surface;        // سطح البطاقات/الفقاعات الواردة
        public Color Tonal;
        public Color Border;
        public Color Text;
        public Color SecondaryText;
        public Color Primary;
        public Color OnPrimary;
        public Color MyBubble;
        public Color TerminalBody;
        public Color TerminalHead;
        public Color TerminalText;
        public Color TerminalPrompt;
        public Color TerminalSuccess;
        public Color WarningBg;
        public Color WarningText;
        public Color WarningBorder;
        public Color Success;
        public Color Danger;
        public Color ShadowColor;
        public Color TerminalMuted;  // بيانات رأس الطرفية الثانوية
        public Color AvatarStart;    // قرص الهوية: تدرج قطري (موضع الجرأة الوحيد)
        public Color AvatarEnd;
        public Color OnAvatar;

        // أسماء مستعارة لمواقع النداء القائمة (نفس القيم، لا ألوان جديدة)
        public Color PrimaryContainer { get { return MyBubble; } }
        public Color OnPrimaryContainer { get { return Text; } }
        public Color Secondary { get { return SecondaryText; } }
        public Color SecondaryContainer { get { return Tonal; } }
        public Color OnSecondaryContainer { get { return Text; } }
        public Color SurfaceContainer { get { return Surface; } }
        public Color SurfaceVariant { get { return Tonal; } }
        public Color OnSurface { get { return Text; } }
        public Color OnSurfaceVariant { get { return SecondaryText; } }
        public Color Outline { get { return Border; } }
        public Color Error { get { return Danger; } }
        public Color AmberText { get { return WarningText; } }
        public Color CodeSurface { get { return TerminalBody; } }
        public Color CodeText { get { return TerminalText; } }

        private static Color C(int r, int g, int b) { return Color.FromArgb(r, g, b); }

        // الشفافية الوحيدة المسموحة خارج هذا الصنف تمر من هنا:
        // hover ‏8% = 20، pressed ‏12% = 31، معطّل محتوى 38% = 97 وتعبئة 12% = 31
        public static Color WithAlpha(Color color, int alpha)
        {
            if (alpha < 0) alpha = 0;
            if (alpha > 255) alpha = 255;
            return Color.FromArgb(alpha, color);
        }

        public static MaterialTokens Light()
        {
            MaterialTokens t = new MaterialTokens();
            t.IsDark = false;
            t.ChatBg = C(0xF7, 0xF9, 0xFD);
            t.SidebarBg = C(0xE9, 0xEF, 0xF9); // أعمق من خلفية المحادثة: فصل نغمي بلا خطوط
            t.Surface = C(0xFF, 0xFF, 0xFF);
            t.Tonal = C(0xEE, 0xF3, 0xFC);
            t.Border = C(0xE1, 0xE8, 0xF5);
            t.Text = C(0x0B, 0x1B, 0x45);
            t.SecondaryText = C(0x40, 0x52, 0x7D); // تباين ثانوي أعلى (حكم 4)
            t.Primary = C(0x0B, 0x62, 0xE0);
            t.OnPrimary = C(0xFF, 0xFF, 0xFF);
            t.MyBubble = C(0xCF, 0xE1, 0xFF);
            t.TerminalBody = C(0x06, 0x15, 0x30);
            t.TerminalHead = C(0x0A, 0x2A, 0x5C);
            t.TerminalText = C(0xE6, 0xED, 0xF8);
            t.TerminalPrompt = C(0x5C, 0xC8, 0xFF);
            t.TerminalSuccess = C(0x4A, 0xDE, 0x80);
            t.WarningBg = C(0xFF, 0xEB, 0xC2);
            t.WarningText = C(0x7A, 0x43, 0x00);
            t.WarningBorder = C(0xF3, 0xD3, 0x8A);
            t.Success = C(0x0B, 0x7A, 0x48);
            t.Danger = C(0xC9, 0x34, 0x34);
            t.ShadowColor = C(0x1B, 0x3A, 0x75);
            t.TerminalMuted = C(0xA8, 0xBC, 0xDD);
            t.AvatarStart = C(0x0B, 0x62, 0xE0);
            t.AvatarEnd = C(0x07, 0x3A, 0x7D);
            t.OnAvatar = C(0xFF, 0xFF, 0xFF);
            return t;
        }

        public static MaterialTokens Dark()
        {
            MaterialTokens t = new MaterialTokens();
            t.IsDark = true;
            t.ChatBg = C(0x0B, 0x11, 0x20); // أغمق من الجانبي: فصل نغمي بلا خطوط
            t.SidebarBg = C(0x14, 0x1E, 0x33);
            t.Surface = C(0x18, 0x23, 0x3A);
            t.Tonal = C(0x1E, 0x2A, 0x45);
            t.Border = C(0x2A, 0x37, 0x56);
            t.Text = C(0xE8, 0xEE, 0xFC);
            t.SecondaryText = C(0xB8, 0xC6, 0xE2); // تباين ثانوي أعلى (حكم 4)
            t.Primary = C(0x5B, 0x9B, 0xFF);
            t.OnPrimary = C(0x06, 0x15, 0x2F);
            t.MyBubble = C(0x1F, 0x3F, 0x73);
            t.TerminalBody = C(0x08, 0x0D, 0x19);
            t.TerminalHead = C(0x10, 0x1C, 0x36);
            t.TerminalText = C(0xE6, 0xED, 0xF8);
            t.TerminalPrompt = C(0x5C, 0xC8, 0xFF);
            t.TerminalSuccess = C(0x4A, 0xDE, 0x80);
            t.WarningBg = C(0x33, 0x2A, 0x1B); // كهرمان غامق أقل تشبعًا (حكم 4)
            t.WarningText = C(0xE9, 0xCB, 0x96);
            t.WarningBorder = C(0x8A, 0x72, 0x40);
            t.Success = C(0x4A, 0xDE, 0x80);
            t.Danger = C(0xFF, 0x8A, 0x80);
            t.ShadowColor = C(0x1B, 0x3A, 0x75);
            t.TerminalMuted = C(0xA8, 0xBC, 0xDD);
            t.AvatarStart = C(0x2F, 0x74, 0xD6);
            t.AvatarEnd = C(0x17, 0x3F, 0x7A);
            t.OnAvatar = C(0xFF, 0xFF, 0xFF);
            return t;
        }
    }

    internal enum IconKind
    {
        None, Paperclip, Send, Copy, Check, Close, SunMoon, Sun, Moon, Shield, Clock, List, Monitor,
        Settings, Code, Chat, Command, Warning
    }

    // خطوط مشتركة مخزنة: لا إنشاء خط لكل عنصر ولا تسريب مقابض GDI
    internal static class FontCache
    {
        private static readonly Dictionary<string, Font> Cache = new Dictionary<string, Font>();

        public static Font Get(string family, float size, bool bold)
        {
            string key = family + "|" + size.ToString(CultureInfo.InvariantCulture) + "|" + bold;
            Font font;
            if (!Cache.TryGetValue(key, out font))
            {
                font = new Font(family, size, bold ? FontStyle.Bold : FontStyle.Regular);
                Cache[key] = font;
            }
            return font;
        }

        private static int _semiboldState = 0; // 0=لم يُفحص 1=موجود 2=غير موجود

        // Segoe UI Semibold إن وُجد فعليًا وقت التشغيل، وإلا Segoe UI Bold
        public static Font GetSemibold(float size)
        {
            if (_semiboldState == 0)
            {
                _semiboldState = 2;
                try
                {
                    using (System.Drawing.Text.InstalledFontCollection fonts =
                        new System.Drawing.Text.InstalledFontCollection())
                    {
                        foreach (FontFamily family in fonts.Families)
                        {
                            if (family.Name == "Segoe UI Semibold") { _semiboldState = 1; break; }
                        }
                    }
                }
                catch (Exception ex) { System.Diagnostics.Debug.WriteLine(ex.Message); }
            }
            return _semiboldState == 1
                ? Get("Segoe UI Semibold", size, false)
                : Get("Segoe UI", size, true);
        }
    }

    internal static class MaterialDraw
    {
        public static System.Drawing.Drawing2D.GraphicsPath RoundedRect(Rectangle rect, int radius)
        {
            System.Drawing.Drawing2D.GraphicsPath path = new System.Drawing.Drawing2D.GraphicsPath();
            int diameter = radius * 2;
            if (diameter > rect.Width) diameter = rect.Width;
            if (diameter > rect.Height) diameter = rect.Height;
            if (diameter <= 0)
            {
                path.AddRectangle(rect);
                return path;
            }
            Rectangle arc = new Rectangle(rect.X, rect.Y, diameter, diameter);
            path.AddArc(arc, 180, 90);
            arc.X = rect.Right - diameter;
            path.AddArc(arc, 270, 90);
            arc.Y = rect.Bottom - diameter;
            path.AddArc(arc, 0, 90);
            arc.X = rect.X;
            path.AddArc(arc, 90, 90);
            path.CloseFigure();
            return path;
        }

        public static void Prepare(Graphics g)
        {
            g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;
        }

        private static int _mdl2State = 0; // 0=لم يُفحص 1=موجود 2=غير موجود

        // Segoe MDL2 Assets موجود في ويندوز 10 منذ 1507؛ يُتحقق من وجوده
        // فعليًا وقت التشغيل، وغيابه يعني الرجوع للرسم المتجهي أدناه.
        private static bool HasMdl2()
        {
            if (_mdl2State != 0) return _mdl2State == 1;
            _mdl2State = 2;
            try
            {
                using (System.Drawing.Text.InstalledFontCollection fonts =
                    new System.Drawing.Text.InstalledFontCollection())
                {
                    foreach (FontFamily family in fonts.Families)
                    {
                        if (family.Name == "Segoe MDL2 Assets") { _mdl2State = 1; break; }
                    }
                }
            }
            catch (Exception ex) { System.Diagnostics.Debug.WriteLine(ex.Message); }
            return _mdl2State == 1;
        }

        private static bool TryDrawMdl2(Graphics g, IconKind kind, Rectangle rect, Color color, bool rtl)
        {
            string glyph = null;
            if (kind == IconKind.Paperclip) glyph = "\uE723";      // Attach
            // Send لا يُرسم بحرف MDL2 أبدًا: مقاييسه قصّت السهم داخل الدائرة؛ متجهي أدناه
            else if (kind == IconKind.Copy) glyph = "\uE8C8";      // Copy
            else if (kind == IconKind.Check) glyph = "\uE73E";     // CheckMark
            else if (kind == IconKind.Close) glyph = "\uE711";     // Cancel
            else if (kind == IconKind.SunMoon || kind == IconKind.Sun) glyph = "\uE706"; // Brightness (شمس)
            else if (kind == IconKind.Moon) glyph = "\uE708";      // QuietHours (هلال)
            else if (kind == IconKind.Settings) glyph = "\uE713";  // Settings
            else if (kind == IconKind.Code) glyph = "\uE943";      // Code
            else if (kind == IconKind.Chat) glyph = "\uE8BD";      // Message
            else if (kind == IconKind.Command) glyph = "\uE756";   // CommandPrompt
            else if (kind == IconKind.Warning) glyph = "\uE7BA";   // Warning
            if (glyph == null || !HasMdl2()) return false;
            using (Font font = new Font("Segoe MDL2 Assets", rect.Height * 0.72f, FontStyle.Regular, GraphicsUnit.Pixel))
            {
                System.Drawing.Drawing2D.GraphicsState state = g.Save();
                try
                {
                    if (kind == IconKind.Send && rtl)
                    {
                        // عكس أفقي في RTL: الإرسال يتجه لليسار (اتجاه التقدم)
                        g.TranslateTransform(rect.X + rect.Width, rect.Y);
                        g.ScaleTransform(-1f, 1f);
                        TextRenderer.DrawText(g, glyph, font,
                            new Rectangle(0, 0, rect.Width, rect.Height), color,
                            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter |
                            TextFormatFlags.NoPadding);
                    }
                    else
                    {
                        TextRenderer.DrawText(g, glyph, font, rect, color,
                            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter |
                            TextFormatFlags.NoPadding);
                    }
                }
                finally { g.Restore(state); }
            }
            return true;
        }

        // أيقونات: Segoe MDL2 Assets إن وُجد، وإلا مسارات GDI+ متجهية.
        // بلا إيموجي وبلا صور نقطية.
        public static void DrawIcon(Graphics g, IconKind kind, Rectangle rect, Color color, bool rtl)
        {
            if (kind == IconKind.None) return;
            if (TryDrawMdl2(g, kind, rect, color, rtl)) return;
            using (Pen pen = new Pen(color, 1.8f))
            {
                pen.StartCap = System.Drawing.Drawing2D.LineCap.Round;
                pen.EndCap = System.Drawing.Drawing2D.LineCap.Round;
                pen.LineJoin = System.Drawing.Drawing2D.LineJoin.Round;
                float x = rect.X, y = rect.Y, w = rect.Width, h = rect.Height;
                if (kind == IconKind.Paperclip)
                {
                    using (System.Drawing.Drawing2D.GraphicsPath p = new System.Drawing.Drawing2D.GraphicsPath())
                    {
                        p.AddLine(x + w * 0.72f, y + h * 0.18f, x + w * 0.30f, y + h * 0.62f);
                        p.AddArc(x + w * 0.14f, y + h * 0.46f, w * 0.34f, h * 0.40f, 135, 180);
                        p.AddLine(x + w * 0.48f, y + h * 0.86f, x + w * 0.84f, y + h * 0.44f);
                        p.AddArc(x + w * 0.58f, y + h * 0.10f, w * 0.34f, h * 0.38f, -45, 180);
                        g.DrawPath(pen, p);
                    }
                }
                else if (kind == IconKind.Send)
                {
                    // سهم إرسال متجهي موسّط، معكوس لليسار في RTL (اتجاه
                    // التقدم)، بأطراف مستديرة وداخل هامش آمن من الدائرة
                    float dir = rtl ? -1f : 1f;
                    float cx = x + w / 2f;
                    float cy = y + h / 2f;
                    float half = w * 0.30f;
                    float head = w * 0.20f;
                    using (Pen arrow = new Pen(color, Math.Max(2f, h * 0.11f)))
                    {
                        arrow.StartCap = System.Drawing.Drawing2D.LineCap.Round;
                        arrow.EndCap = System.Drawing.Drawing2D.LineCap.Round;
                        arrow.LineJoin = System.Drawing.Drawing2D.LineJoin.Round;
                        using (System.Drawing.Drawing2D.GraphicsPath p =
                            new System.Drawing.Drawing2D.GraphicsPath())
                        {
                            p.AddLine(cx - dir * half, cy, cx + dir * half, cy);
                            p.StartFigure();
                            p.AddLine(cx + dir * (half - head), cy - head,
                                cx + dir * half, cy);
                            p.AddLine(cx + dir * half, cy,
                                cx + dir * (half - head), cy + head);
                            g.DrawPath(arrow, p);
                        }
                    }
                }
                else if (kind == IconKind.Copy)
                {
                    float backX = rtl ? x + w * 0.08f : x + w * 0.34f;
                    float frontX = rtl ? x + w * 0.34f : x + w * 0.08f;
                    using (System.Drawing.Drawing2D.GraphicsPath back = RoundedRect(
                        new Rectangle((int)backX, (int)(y + h * 0.08f), (int)(w * 0.58f), (int)(h * 0.62f)), 3))
                    using (System.Drawing.Drawing2D.GraphicsPath front = RoundedRect(
                        new Rectangle((int)frontX, (int)(y + h * 0.30f), (int)(w * 0.58f), (int)(h * 0.62f)), 3))
                    {
                        g.DrawPath(pen, back);
                        g.DrawPath(pen, front);
                    }
                }
                else if (kind == IconKind.Check)
                {
                    g.DrawLines(pen, new PointF[]
                    {
                        new PointF(x + w * 0.14f, y + h * 0.54f),
                        new PointF(x + w * 0.40f, y + h * 0.80f),
                        new PointF(x + w * 0.86f, y + h * 0.22f)
                    });
                }
                else if (kind == IconKind.Close)
                {
                    g.DrawLine(pen, x + w * 0.22f, y + h * 0.22f, x + w * 0.78f, y + h * 0.78f);
                    g.DrawLine(pen, x + w * 0.78f, y + h * 0.22f, x + w * 0.22f, y + h * 0.78f);
                }
                else if (kind == IconKind.Sun)
                {
                    // شمس متجهية: قرص + 8 أشعة (بديل غياب MDL2)
                    g.DrawEllipse(pen, x + w * 0.32f, y + h * 0.32f, w * 0.36f, h * 0.36f);
                    for (int i = 0; i < 8; i++)
                    {
                        double a = i * Math.PI / 4.0;
                        g.DrawLine(pen,
                            x + w * 0.50f + (float)Math.Cos(a) * w * 0.30f,
                            y + h * 0.50f + (float)Math.Sin(a) * h * 0.30f,
                            x + w * 0.50f + (float)Math.Cos(a) * w * 0.46f,
                            y + h * 0.50f + (float)Math.Sin(a) * h * 0.46f);
                    }
                }
                else if (kind == IconKind.SunMoon || kind == IconKind.Moon)
                {
                    using (System.Drawing.Drawing2D.GraphicsPath p = new System.Drawing.Drawing2D.GraphicsPath())
                    {
                        p.AddArc(x + w * 0.18f, y + h * 0.14f, w * 0.64f, h * 0.72f, 110, 220);
                        p.AddArc(x + w * 0.38f, y + h * 0.14f, w * 0.52f, h * 0.72f, -70, -220);
                        p.CloseFigure();
                        g.DrawPath(pen, p);
                    }
                }
                else if (kind == IconKind.Settings)
                {
                    g.DrawEllipse(pen, x + w * 0.32f, y + h * 0.32f, w * 0.36f, h * 0.36f);
                    for (int i = 0; i < 8; i++)
                    {
                        double a = i * Math.PI / 4.0;
                        g.DrawLine(pen,
                            x + w * 0.50f + (float)Math.Cos(a) * w * 0.30f,
                            y + h * 0.50f + (float)Math.Sin(a) * h * 0.30f,
                            x + w * 0.50f + (float)Math.Cos(a) * w * 0.44f,
                            y + h * 0.50f + (float)Math.Sin(a) * h * 0.44f);
                    }
                }
                else if (kind == IconKind.Code)
                {
                    g.DrawLines(pen, new PointF[]
                    {
                        new PointF(x + w * 0.36f, y + h * 0.24f),
                        new PointF(x + w * 0.14f, y + h * 0.50f),
                        new PointF(x + w * 0.36f, y + h * 0.76f)
                    });
                    g.DrawLines(pen, new PointF[]
                    {
                        new PointF(x + w * 0.64f, y + h * 0.24f),
                        new PointF(x + w * 0.86f, y + h * 0.50f),
                        new PointF(x + w * 0.64f, y + h * 0.76f)
                    });
                    g.DrawLine(pen, x + w * 0.56f, y + h * 0.18f, x + w * 0.44f, y + h * 0.82f);
                }
                else if (kind == IconKind.Chat)
                {
                    using (System.Drawing.Drawing2D.GraphicsPath p = RoundedRect(
                        new Rectangle((int)(x + w * 0.12f), (int)(y + h * 0.16f),
                            (int)(w * 0.76f), (int)(h * 0.54f)), 4))
                    {
                        g.DrawPath(pen, p);
                    }
                    g.DrawLines(pen, new PointF[]
                    {
                        new PointF(x + w * 0.66f, y + h * 0.70f),
                        new PointF(x + w * 0.66f, y + h * 0.88f),
                        new PointF(x + w * 0.44f, y + h * 0.70f)
                    });
                }
                else if (kind == IconKind.Command)
                {
                    g.DrawLines(pen, new PointF[]
                    {
                        new PointF(x + w * 0.16f, y + h * 0.30f),
                        new PointF(x + w * 0.40f, y + h * 0.50f),
                        new PointF(x + w * 0.16f, y + h * 0.70f)
                    });
                    g.DrawLine(pen, x + w * 0.50f, y + h * 0.72f, x + w * 0.86f, y + h * 0.72f);
                }
                else if (kind == IconKind.Warning)
                {
                    using (System.Drawing.Drawing2D.GraphicsPath p = new System.Drawing.Drawing2D.GraphicsPath())
                    {
                        p.AddPolygon(new PointF[]
                        {
                            new PointF(x + w * 0.50f, y + h * 0.12f),
                            new PointF(x + w * 0.90f, y + h * 0.84f),
                            new PointF(x + w * 0.10f, y + h * 0.84f)
                        });
                        g.DrawPath(pen, p);
                    }
                    g.DrawLine(pen, x + w * 0.50f, y + h * 0.40f, x + w * 0.50f, y + h * 0.62f);
                    g.DrawEllipse(pen, x + w * 0.50f - 1f, y + h * 0.70f, 2f, 2f);
                }
                else if (kind == IconKind.Shield)
                {
                    using (System.Drawing.Drawing2D.GraphicsPath p = new System.Drawing.Drawing2D.GraphicsPath())
                    {
                        p.AddLine(x + w * 0.50f, y + h * 0.08f, x + w * 0.84f, y + h * 0.20f);
                        p.AddLine(x + w * 0.84f, y + h * 0.20f, x + w * 0.84f, y + h * 0.52f);
                        p.AddArc(x + w * 0.16f, y + h * 0.30f, w * 0.68f, h * 0.62f, 0, 180);
                        p.AddLine(x + w * 0.16f, y + h * 0.52f, x + w * 0.16f, y + h * 0.20f);
                        p.CloseFigure();
                        g.DrawPath(pen, p);
                    }
                    g.DrawLines(pen, new PointF[]
                    {
                        new PointF(x + w * 0.36f, y + h * 0.50f),
                        new PointF(x + w * 0.47f, y + h * 0.62f),
                        new PointF(x + w * 0.66f, y + h * 0.36f)
                    });
                }
                else if (kind == IconKind.Clock)
                {
                    g.DrawEllipse(pen, x + w * 0.12f, y + h * 0.12f, w * 0.76f, h * 0.76f);
                    g.DrawLine(pen, x + w * 0.50f, y + h * 0.50f, x + w * 0.50f, y + h * 0.28f);
                    g.DrawLine(pen, x + w * 0.50f, y + h * 0.50f, x + w * 0.66f, y + h * 0.58f);
                }
                else if (kind == IconKind.List)
                {
                    float[] rows = new float[] { 0.26f, 0.50f, 0.74f };
                    for (int i = 0; i < rows.Length; i++)
                    {
                        g.DrawLine(pen, x + w * 0.38f, y + h * rows[i], x + w * 0.88f, y + h * rows[i]);
                        g.DrawEllipse(pen, x + w * 0.14f, y + h * rows[i] - 1.5f, 3f, 3f);
                    }
                }
                else if (kind == IconKind.Monitor)
                {
                    using (System.Drawing.Drawing2D.GraphicsPath p = RoundedRect(
                        new Rectangle((int)(x + w * 0.10f), (int)(y + h * 0.16f),
                            (int)(w * 0.80f), (int)(h * 0.56f)), 3))
                    {
                        g.DrawPath(pen, p);
                    }
                    g.DrawLine(pen, x + w * 0.50f, y + h * 0.72f, x + w * 0.50f, y + h * 0.86f);
                    g.DrawLine(pen, x + w * 0.32f, y + h * 0.88f, x + w * 0.68f, y + h * 0.88f);
                }
            }
        }

        // قرص هوية متدرج قطريًا بين لوني توكن، بحرف بلون OnAvatar
        public static void FillAvatarDisc(Graphics g, Rectangle rect,
            Color start, Color end, string letter, float letterSize, Color letterColor)
        {
            // قرص مصمت بلا تدرج (حكم 4: لا تدرجات)
            using (SolidBrush brush = new SolidBrush(start))
            {
                g.FillEllipse(brush, rect);
            }
            TextRenderer.DrawText(g, letter, FontCache.Get("Segoe UI", letterSize, true),
                rect, letterColor,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter |
                TextFormatFlags.NoPadding);
        }
    }

    // ظل محسب مرة واحدة لكل نصف قطر: صورة SDF صغيرة تُرسم 9 شرائح
    // (blur=10، إزاحة y ‏3، ألفا 22، اللون من التوكنات). لا blur حي أبدًا.
    // الوضع الفاتح فقط؛ الغامق يستعمل الحدود بدلًا منه.
    internal static class ShadowCache
    {
        private const int Blur = 10;
        private const int Margin = 12; // blur + هامش أمان
        private const int MaxAlpha = 22;
        private static readonly Dictionary<long, Bitmap> Cache = new Dictionary<long, Bitmap>();

        private static Bitmap Get(int radius, Color color)
        {
            long key = ((long)radius << 32) | (uint)color.ToArgb();
            Bitmap bmp;
            if (Cache.TryGetValue(key, out bmp)) return bmp;
            int corner = radius + Margin;
            int size = corner * 2 + 1;
            bmp = new Bitmap(size, size, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
            float center = (size - 1) / 2f;
            float half = (size - Margin * 2) / 2f;
            for (int py = 0; py < size; py++)
            {
                for (int px = 0; px < size; px++)
                {
                    float qx = Math.Abs(px - center) - (half - radius);
                    float qy = Math.Abs(py - center) - (half - radius);
                    float ox = qx > 0f ? qx : 0f;
                    float oy = qy > 0f ? qy : 0f;
                    float outside = (float)Math.Sqrt(ox * ox + oy * oy);
                    float inside = Math.Min(Math.Max(qx, qy), 0f);
                    float dist = outside + inside;
                    float factor = 1f - dist / Blur;
                    if (factor < 0f) factor = 0f;
                    if (factor > 1f) factor = 1f;
                    int alpha = (int)Math.Round(MaxAlpha * factor);
                    bmp.SetPixel(px, py, MaterialTokens.WithAlpha(color, alpha));
                }
            }
            Cache[key] = bmp;
            return bmp;
        }

        public static void Draw(Graphics g, Rectangle rect, int radius, Color color)
        {
            if (rect.Width <= 0 || rect.Height <= 0) return;
            Bitmap bmp = Get(radius, color);
            int corner = radius + Margin;
            Rectangle dest = new Rectangle(
                rect.X - Margin, rect.Y + 3 - Margin,
                rect.Width + Margin * 2, rect.Height + Margin * 2);
            if (dest.Width < corner * 2) corner = dest.Width / 2;
            if (dest.Height < corner * 2) corner = Math.Min(corner, dest.Height / 2);
            if (corner <= 0) return;
            int srcMid = bmp.Width - corner * 2; // 1 عادة: الشريحة الوسطى تتمدد
            System.Drawing.Drawing2D.GraphicsState state = g.Save();
            try
            {
                g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.NearestNeighbor;
                g.PixelOffsetMode = System.Drawing.Drawing2D.PixelOffsetMode.Half;
                int[] dx = new int[] { dest.X, dest.X + corner, dest.Right - corner };
                int[] dw = new int[] { corner, dest.Width - corner * 2, corner };
                int[] dy = new int[] { dest.Y, dest.Y + corner, dest.Bottom - corner };
                int[] dh = new int[] { corner, dest.Height - corner * 2, corner };
                int[] sx = new int[] { 0, corner, bmp.Width - corner };
                int[] sw = new int[] { corner, srcMid, corner };
                int[] sy = new int[] { 0, corner, bmp.Height - corner };
                int[] sh = new int[] { corner, srcMid, corner };
                for (int row = 0; row < 3; row++)
                {
                    for (int col = 0; col < 3; col++)
                    {
                        if (dw[col] <= 0 || dh[row] <= 0) continue;
                        g.DrawImage(bmp,
                            new Rectangle(dx[col], dy[row], dw[col], dh[row]),
                            new Rectangle(sx[col], sy[row], sw[col], sh[row]),
                            GraphicsUnit.Pixel);
                    }
                }
            }
            finally { g.Restore(state); }
        }

        public static void DisposeAll()
        {
            foreach (Bitmap bmp in Cache.Values) bmp.Dispose();
            Cache.Clear();
        }
    }

    // زر Material مرسوم يدويًا: زوايا دائرية، حالات hover/pressed/disabled، أيقونة
    internal sealed class MaterialButton : Button
    {
        public Color FillColor = Color.Empty; // تُضبط من التوكنات في ApplyTheme
        public Color BorderColor = Color.Empty;
        public Color FocusColor = Color.Empty;
        // لون نص المعطّل إن اختلف عن ForeColor (Empty = ForeColor نفسه)
        public Color DisabledForeColor = Color.Empty;
        // عرض تجريبي فقط: مظهر مفعّل للحكم البصري مع بقاء Enabled=false
        public bool DemoVisualEnabled = false;
        // عرض تجريبي فقط: إظهار hover/حلقة تركيز للقطة المختبر بلا تفعيل
        public bool ForceHover = false;
        public bool ForceFocusRing = false;
        public int Radius = 12;
        public IconKind Icon = IconKind.None;
        private bool _hover;
        private bool _pressed;

        public MaterialButton()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint |
                ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
            DoubleBuffered = false; // إلغاء أي تركيب ضبطه الأساس
            SetStyle(ControlStyles.AllPaintingInWmPaint, true);
            FlatStyle = FlatStyle.Flat;
            FlatAppearance.BorderSize = 0;
        }

        protected override CreateParams CreateParams
        {
            get
            {
                CreateParams cp = base.CreateParams;
                cp.Style &= ~0x00800000;   // WS_BORDER
                cp.Style &= ~0x00400000;   // WS_DLGFRAME
                cp.ExStyle &= ~0x00000200; // WS_EX_CLIENTEDGE
                cp.ExStyle &= ~0x00020000; // WS_EX_STATICEDGE
                cp.ExStyle &= ~0x00000100; // WS_EX_WINDOWEDGE
                cp.ExStyle &= ~0x00000001; // WS_EX_DLGMODALFRAME
                cp.ExStyle &= ~0x02000000; // WS_EX_COMPOSITED: خط رمادي أعلى/يسار
                return cp;
            }
        }


        public override Size GetPreferredSize(Size proposedSize)
        {
            Size textSize = TextRenderer.MeasureText(Text, Font);
            // أيقونة وحدها 22 كما في الرسم (لا 17)، ومع نص 17+فجوة 7
            int iconWidth = Icon == IconKind.None ? 0 : (Text.Length == 0 ? 22 : 24);
            // الحد الأدنى/الأقصى جزء من الحجم المفضل: تجاوزهما كان يجعل
            // عمود الجدول أضيق من الزر (إرسال 44 في عمود ~31) فيُقصّ
            // الزر من اليسار ويتداخل المشبك معه.
            int w = textSize.Width + iconWidth + Padding.Left + Padding.Right + 6;
            int h = Math.Max(textSize.Height, 20) + Padding.Top + Padding.Bottom + 4;
            if (w < MinimumSize.Width) w = MinimumSize.Width;
            if (h < MinimumSize.Height) h = MinimumSize.Height;
            if (MaximumSize.Width > 0 && w > MaximumSize.Width) w = MaximumSize.Width;
            if (MaximumSize.Height > 0 && h > MaximumSize.Height) h = MaximumSize.Height;
            return new Size(w, h);
        }


        // لا منطقة غير عميلة أصلًا: ويندوز كان يرسم خطًا رماديًا حادًا
        // أعلى/يسار حدود العنصر (NC border) خارج زوايانا المدورة.
        protected override void WndProc(ref Message m)
        {
            if (m.Msg == 0x0083 || m.Msg == 0x0085) return; // WM_NCCALCSIZE / WM_NCPAINT
            base.WndProc(ref m);
        }

        protected override void OnMouseEnter(EventArgs e) { _hover = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { _hover = false; _pressed = false; Invalidate(); base.OnMouseLeave(e); }
        protected override void OnMouseDown(MouseEventArgs e) { _pressed = true; Invalidate(); base.OnMouseDown(e); }
        protected override void OnMouseUp(MouseEventArgs e) { _pressed = false; Invalidate(); base.OnMouseUp(e); }
        protected override void OnEnabledChanged(EventArgs e) { Invalidate(); base.OnEnabledChanged(e); }

        protected override void OnPaintBackground(PaintEventArgs e)
        {
            // مسح بلون تعبئة الأب الفعلي (بطاقة الموافقة كهرمانية):
            // المسح بـ BackColor الخاطئ كان الهالة خلف زوايا الزرين.
            using (SolidBrush bg = new SolidBrush(Ui.ParentFill(this)))
            {
                e.Graphics.FillRectangle(bg, ClientRectangle);
            }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            MaterialDraw.Prepare(g);
            using (SolidBrush bg = new SolidBrush(Ui.ParentFill(this)))
            {
                g.FillRectangle(bg, ClientRectangle);
            }
            int radius = Ui.S(Radius);
            if (radius > Height / 2) radius = Height / 2;
            Rectangle rect = new Rectangle(1, 1, Width - 3, Height - 3);
            Color fill = FillColor;
            Color fore = ForeColor;
            bool visualEnabled = Enabled || DemoVisualEnabled;
            if (!visualEnabled)
            {
                // معطّل حقيقي بتباين مقروء: تعبئة 18% ومحتوى 60% (كان
                // 12%/38% فبدا باهتًا مغسولًا). أزرار primary تعطي
                // DisabledForeColor لون نص داكنًا/فاتحًا من التوكنات.
                fill = MaterialTokens.WithAlpha(fill, 46);
                fore = MaterialTokens.WithAlpha(
                    DisabledForeColor.IsEmpty ? fore : DisabledForeColor, 153);
            }
            using (System.Drawing.Drawing2D.GraphicsPath path = MaterialDraw.RoundedRect(rect, radius))
            {
                using (SolidBrush brush = new SolidBrush(fill))
                {
                    g.FillPath(brush, path);
                }
                if ((Enabled && (_hover || _pressed)) || ForceHover)
                {
                    int alpha = _pressed ? 31 : 20; // pressed ‏12% / hover ‏8%
                    using (SolidBrush overlay = new SolidBrush(MaterialTokens.WithAlpha(fore, alpha)))
                    {
                        g.FillPath(overlay, path);
                    }
                }
                Color borderColor = visualEnabled ? BorderColor
                    : MaterialTokens.WithAlpha(BorderColor, 140);
                using (Pen border = new Pen(borderColor, 1f))
                {
                    g.DrawPath(border, path);
                }
            }
            bool rtl = RightToLeft == RightToLeft.Yes;
            Size textSize = TextRenderer.MeasureText(Text, Font);
            // زر أيقونة وحده (إرسال 44/مشبك 36): أيقونة أكبر موسّطة،
            // لا 17 ثابتة تائهة في الدائرة
            int iconSize = Icon == IconKind.None ? 0
                : Text.Length == 0 ? Math.Min(22, Height - 12) : 17;
            if (iconSize < 12 && Icon != IconKind.None) iconSize = 12;
            // الفجوة بين أيقونة ونص فقط: بلا نص كانت تزحزح أيقونة
            // الإرسال 44 عن المركز +3px
            int gap = iconSize > 0 && Text.Length > 0 ? 7 : 0;
            int totalWidth = textSize.Width + iconSize + gap;
            int startX = (Width - totalWidth) / 2;
            int textY = (Height - textSize.Height) / 2;
            Rectangle iconRect;
            Rectangle textRect;
            if (rtl)
            {
                iconRect = new Rectangle(startX + textSize.Width + gap, (Height - iconSize) / 2, iconSize, iconSize);
                textRect = new Rectangle(startX, textY, textSize.Width, textSize.Height);
            }
            else
            {
                iconRect = new Rectangle(startX, (Height - iconSize) / 2, iconSize, iconSize);
                textRect = new Rectangle(startX + iconSize + gap, textY, textSize.Width, textSize.Height);
            }
            if (iconSize > 0) MaterialDraw.DrawIcon(g, Icon, iconRect, fore, rtl);
            TextRenderer.DrawText(g, Text, Font, textRect, fore,
                TextFormatFlags.NoPadding | TextFormatFlags.VerticalCenter |
                (rtl ? TextFormatFlags.RightToLeft : TextFormatFlags.Left));
            if (Focused || ForceFocusRing)
            {
                // حلقة تركيز واضحة 2px دائمًا عند التركيز (لا اعتماد
                // على ShowFocusCues: زر الرفض الافتراضي يجب أن يُرى)
                Rectangle focus = new Rectangle(2, 2, Width - 5, Height - 5);
                using (System.Drawing.Drawing2D.GraphicsPath focusPath =
                    MaterialDraw.RoundedRect(focus, Math.Max(2, radius - 1)))
                using (Pen focusPen = new Pen(FocusColor.IsEmpty ? fore : FocusColor, 2.5f))
                {
                    g.DrawPath(focusPen, focusPath);
                }
            }
        }
    }

    // بطاقة Material: زوايا دائرية 14 + ظل إزاحة رخيص بلا blur
    internal class RoundedPanel : TableLayoutPanel
    {
        public Color FillColor = Color.Empty; // من التوكنات في ApplyTheme
        public Color BorderColor = Color.Empty;
        public float BorderWidth = 1f;
        public int Radius = 12; // بطاقات 12 (فقاعات 16 ومؤلف 16 في مواضعها)
        public bool Shadow = false; // لا ظلال (حكم 4): حدود 1px بدلًا منها
        public bool UseShadow = false;  // لا ظلال في أي وضع (حكم 4)
        public bool ForceBorder = false; // بطاقة الموافقة: حدود تحذير دائمًا
        public bool SuppressLightBorder = false; // فاتح: السطح/المساحة يفصلان، لا خط
        public bool ThemeIsDark = false;
        public Color ShadowColor = Color.Empty;

        public RoundedPanel()
        {
            // حاوية تخطيط (TableLayoutPanel): RightToLeft=No دائمًا حتى لا
            // تنعكس الأعمدة؛ المواضع الفيزيائية اليدوية هي المرجع الوحيد.
            RightToLeft = RightToLeft.No;
            BorderStyle = BorderStyle.None;
            CellBorderStyle = TableLayoutPanelCellBorderStyle.None;
            SetStyle(ControlStyles.AllPaintingInWmPaint |
                ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
            DoubleBuffered = false; // إلغاء أي تركيب ضبطه الأساس
            SetStyle(ControlStyles.AllPaintingInWmPaint, true);
        }

        protected override CreateParams CreateParams
        {
            get
            {
                CreateParams cp = base.CreateParams;
                cp.Style &= ~0x00800000;   // WS_BORDER
                cp.Style &= ~0x00400000;   // WS_DLGFRAME
                cp.ExStyle &= ~0x00000200; // WS_EX_CLIENTEDGE
                cp.ExStyle &= ~0x00020000; // WS_EX_STATICEDGE
                cp.ExStyle &= ~0x00000100; // WS_EX_WINDOWEDGE
                cp.ExStyle &= ~0x00000001; // WS_EX_DLGMODALFRAME
                cp.ExStyle &= ~0x02000000; // WS_EX_COMPOSITED: خط رمادي أعلى/يسار
                return cp;
            }
        }


        // لا منطقة غير عميلة أصلًا: ويندوز كان يرسم خطًا رماديًا حادًا
        // أعلى/يسار حدود العنصر (NC border) خارج زوايانا المدورة.
        protected override void WndProc(ref Message m)
        {
            if (m.Msg == 0x0083 || m.Msg == 0x0085) return; // WM_NCCALCSIZE / WM_NCPAINT
            base.WndProc(ref m);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            // لا حدود خلايا من TableLayoutPanel: كل الرسم في الخلفية
            // أدناه، وOnPaint الأصلي كان يرسم خطًا رماديًا عند حدود
            // البطاقة أعلى/يسار خارج زواياها المدورة.
        }

        protected override void OnPaintBackground(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            MaterialDraw.Prepare(g);
            // مسح بلون الأب الفعلي أولًا: لا شظايا عند زوايا البطاقة
            using (SolidBrush bg = new SolidBrush(Ui.ParentFill(this)))
            {
                g.FillRectangle(bg, ClientRectangle);
            }
            int radius = Ui.S(Radius);
            if (radius > Height / 2) radius = Height / 2;
            if (radius > Width / 2) radius = Width / 2;
            // إزاحة 6px داخل حدود العنصر حتى يظهر الظل (الرسم مقصوص
            // بحدود العنصر، فبطاقة بملء العنصر تخفي ظلها كليًا).
            // ثابتة في الوضعين حتى لا يتغير حجم البطاقة عند التبديل.
            // قُبلت 6 ولم تُرفع إلى 12: الحشوات أصغر منها في مواضع
            // (مؤلف 8، موافقة 2+12 داخليًا، جانبية 12) فرفعها يضغط
            // المحتوى خارج الحد المرسوم؛ تعويض الحشوة يغيّر الارتفاعات
            // التلقائية كلها. الدرزة الخفيفة عند الحافة مقبولة هنا.
            int inset = Shadow ? 6 : 1; // 1 على الأقل: قلم الحدود لا يُقصّ عند الحافة فيغمق أعلى/يسار
            Rectangle rect = new Rectangle(inset, inset,
                Width - 1 - inset * 2, Height - 1 - inset * 2);
            bool drawShadow = Shadow && UseShadow && !ShadowColor.IsEmpty;
            if (drawShadow)
                ShadowCache.Draw(g, rect, radius, ShadowColor);
            using (System.Drawing.Drawing2D.GraphicsPath path = MaterialDraw.RoundedRect(rect, radius))
            {
                using (SolidBrush brush = new SolidBrush(FillColor))
                {
                    g.FillPath(brush, path);
                }
                // حدود 1px دائمًا في الوضعين (حكم 4)، بلا ظل
                {
                    using (Pen border = new Pen(BorderColor, BorderWidth))
                    {
                        g.DrawPath(border, path);
                    }
                }
            }
        }
    }

    internal sealed class DotControl : Control
    {
        public Color DotColor = Color.Empty; // من التوكنات

        public DotControl()
        {
            RightToLeft = RightToLeft.No; // بلا نص: لا وراثة اتجاه
            SetStyle(ControlStyles.AllPaintingInWmPaint |
                ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
            DoubleBuffered = false; // إلغاء أي تركيب ضبطه الأساس
            SetStyle(ControlStyles.AllPaintingInWmPaint, true);
            Size = new Size(12, 12);
            Margin = new Padding(4, 6, 2, 0);
        }

        protected override CreateParams CreateParams
        {
            get
            {
                CreateParams cp = base.CreateParams;
                cp.Style &= ~0x00800000;   // WS_BORDER
                cp.Style &= ~0x00400000;   // WS_DLGFRAME
                cp.ExStyle &= ~0x00000200; // WS_EX_CLIENTEDGE
                cp.ExStyle &= ~0x00020000; // WS_EX_STATICEDGE
                cp.ExStyle &= ~0x00000100; // WS_EX_WINDOWEDGE
                cp.ExStyle &= ~0x00000001; // WS_EX_DLGMODALFRAME
                cp.ExStyle &= ~0x02000000; // WS_EX_COMPOSITED: خط رمادي أعلى/يسار
                return cp;
            }
        }


        protected override void OnPaint(PaintEventArgs e)
        {
            MaterialDraw.Prepare(e.Graphics);
            using (SolidBrush bg = new SolidBrush(Ui.ParentFill(this)))
            {
                e.Graphics.FillRectangle(bg, ClientRectangle);
            }
            using (SolidBrush brush = new SolidBrush(DotColor))
            {
                e.Graphics.FillEllipse(brush, 1, 1, Width - 3, Height - 3);
            }
        }
    }

    // صورة رمزية دائرية: قرص primary بحرف «د» ونقطة حالة خضراء
    internal sealed class AvatarControl : Control
    {
        public Color FillColor = Color.Empty; // AvatarStart من التوكنات
        public Color GradientColor = Color.Empty; // AvatarEnd
        public Color LetterColor = Color.Empty; // OnAvatar
        public Color DotColor = Color.Empty;
        public string Letter = "د";
        public bool ShowDot = false; // لا ادعاء حضور: لا نقطة حالة
        public AvatarControl()
        {
            RightToLeft = RightToLeft.No;
            Size = new Size(36, 36);
            SetStyle(ControlStyles.AllPaintingInWmPaint |
                ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
            DoubleBuffered = false; // إلغاء أي تركيب ضبطه الأساس
            SetStyle(ControlStyles.AllPaintingInWmPaint, true);
        }

        protected override CreateParams CreateParams
        {
            get
            {
                CreateParams cp = base.CreateParams;
                cp.Style &= ~0x00800000;   // WS_BORDER
                cp.Style &= ~0x00400000;   // WS_DLGFRAME
                cp.ExStyle &= ~0x00000200; // WS_EX_CLIENTEDGE
                cp.ExStyle &= ~0x00020000; // WS_EX_STATICEDGE
                cp.ExStyle &= ~0x00000100; // WS_EX_WINDOWEDGE
                cp.ExStyle &= ~0x00000001; // WS_EX_DLGMODALFRAME
                cp.ExStyle &= ~0x02000000; // WS_EX_COMPOSITED: خط رمادي أعلى/يسار
                return cp;
            }
        }
        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            MaterialDraw.Prepare(g);
            using (SolidBrush bg = new SolidBrush(Ui.ParentFill(this))) g.FillRectangle(bg, ClientRectangle);
            int d = Math.Min(Width, Height) - 2;
            Color end = GradientColor.IsEmpty ? FillColor : GradientColor;
            MaterialDraw.FillAvatarDisc(g, new Rectangle(1, 1, d, d),
                FillColor, end, Letter, 13f, LetterColor);
            if (ShowDot && !DotColor.IsEmpty)
            {
                int dot = Math.Max(9, d / 4);
                using (SolidBrush ring = new SolidBrush(Ui.ParentFill(this)))
                    g.FillEllipse(ring, 0, Height - dot - 1, dot + 2, dot + 2);
                using (SolidBrush dotBrush = new SolidBrush(DotColor))
                    g.FillEllipse(dotBrush, 1, Height - dot, dot, dot);
            }
        }
    }

    // شريحة أيقونة مربعة مدورة لعناوين البطاقات
    internal sealed class IconChipControl : Control
    {
        public IconKind Icon = IconKind.None;
        public bool UseAmber = false;
        public Color FillColor = Color.Empty; // نغمي/تحذير من التوكنات
        public Color IconColor = Color.Empty;
        public IconChipControl()
        {
            RightToLeft = RightToLeft.No;
            Size = new Size(28, 28);
            Margin = new Padding(8, 0, 0, 0);
            SetStyle(ControlStyles.AllPaintingInWmPaint |
                ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
            DoubleBuffered = false; // إلغاء أي تركيب ضبطه الأساس
            SetStyle(ControlStyles.AllPaintingInWmPaint, true);
        }

        protected override CreateParams CreateParams
        {
            get
            {
                CreateParams cp = base.CreateParams;
                cp.Style &= ~0x00800000;   // WS_BORDER
                cp.Style &= ~0x00400000;   // WS_DLGFRAME
                cp.ExStyle &= ~0x00000200; // WS_EX_CLIENTEDGE
                cp.ExStyle &= ~0x00020000; // WS_EX_STATICEDGE
                cp.ExStyle &= ~0x00000100; // WS_EX_WINDOWEDGE
                cp.ExStyle &= ~0x00000001; // WS_EX_DLGMODALFRAME
                cp.ExStyle &= ~0x02000000; // WS_EX_COMPOSITED: خط رمادي أعلى/يسار
                return cp;
            }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            MaterialDraw.Prepare(g);
            using (SolidBrush bg = new SolidBrush(Ui.ParentFill(this))) g.FillRectangle(bg, ClientRectangle);
            using (System.Drawing.Drawing2D.GraphicsPath path = MaterialDraw.RoundedRect(
                new Rectangle(1, 1, Width - 3, Height - 3), Ui.S(6))) // صغير 6
            using (SolidBrush brush = new SolidBrush(FillColor))
                g.FillPath(brush, path);
            MaterialDraw.DrawIcon(g, Icon, new Rectangle(5, 5, Width - 10, Height - 10), IconColor, true);
        }
    }

    // ---------- قائمة محادثة افتراضية: عنصر تحكم واحد مرسوم يدويًا ----------
    // لا عنصر تحكم لكل رسالة: تُقاس الارتفاعات مسبقًا ويُرسم المرئي فقط،
    // فلا تتضخم مقابض GDI/النوافذ مع طول المحادثة (سقف 500 عنصر).
    internal enum ChatItemKind { Chat, Command, Code, File, Raw, Empty }

    // مرسل صريح من حقل sender في حمولة القضية فقط، لا استنتاج من النوع:
    // Sherif يرسل الأنواع الأربعة كلها، وDan قد يرسل أي نوع. غياب الحقل
    // أو قيمة مجهولة (قضايا قديمة) = Neutral محايد، لا تخمين.
    internal enum ChatSender { Neutral, Sherif, Dan }

    internal sealed class ChatItem
    {
        public ChatItemKind Kind = ChatItemKind.Raw;
        public string Header = "";
        public string SubHeader = "";     // سطر بيانات ثانٍ (قضية/حالة/وقت) تحت العنوان
        public string Body = "";          // النص الرئيسي كما سيُعرض (مقصوص عند الحاجة)
        public bool BodyIsCode = false;   // LTR Consolas داخل صندوق داكن
        public string Extra = "";         // بيانات نتيجة أمر (كود LTR) أو معلومات ملف
        public bool ExtraIsCode = false;
        public string Secondary = "";     // سطر النتيجة
        public string CopyText = "";      // النص الكامل للنسخ (غير مقصوص)
        public string FileName = "";      // للملف فقط
        public string FileBase64 = "";    // للملف فقط (حفظ نسخة)
        // نتائج التخطيط عند العرض الحالي (تُحسب في Relayout):
        public int Height = 0;
        public string DisplayHeader = "";
        public string DisplaySubHeader = "";
        public string DisplayBody = "";
        public string DisplayExtra = "";
        public string DisplaySecondary = "";
        public int HeaderHeight = 0;
        public int HeaderLineHeight = 0;
        public int SubHeaderHeight = 0;
        public int SubHeaderWidth = 0;  // عرض مقطع الوقت في سطر الترويسة الواحد
        public int HeaderTextWidth = 0; // عرض نص المرسل/النوع في السطر نفسه
        public int BodyHeight = 0;
        public int ExtraHeight = 0;
        public int SecondaryHeight = 0;
        public Rectangle CopyRect = Rectangle.Empty; // نسبة لأعلى الفقاعة
        public Rectangle SaveRect = Rectangle.Empty; // نسبة لأعلى الفقاعة، للملف فقط
        public int BubbleWidth = 0;   // عرض الفقاعة داخل عمود الرسائل
        public int BubbleOffset = 0;  // إزاحتها داخل عمود الرسائل
        public ChatSender Sender = ChatSender.Neutral;
        public bool ShowAvatar = false; // صورة دان 36 بجانب فقاعاته فقط
        public int GapBefore = 10;    // 10 مرسل مختلف / 4 نفس المرسل
        public int ExtraGapBefore = 0; // فجوة إضافية صريحة (عينة العرض فقط)
        public DateTime TimeUtc = DateTime.MinValue; // لتجميع الرسائل
        public bool Grouped = false; // نفس المرسل خلال 5 دقائق: بلا ترويسة/صورة
    }

    internal sealed class VirtualChatControl : Control
    {
        // أعلام قياس/رسم واحدة للعربية في القياس والرسم معًا (حكم Claude):
        public const TextFormatFlags ArabicFlags =
            TextFormatFlags.RightToLeft | TextFormatFlags.Right | TextFormatFlags.WordBreak |
            TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding |
            TextFormatFlags.PreserveGraphicsClipping | TextFormatFlags.PreserveGraphicsTranslateTransform;
        public const TextFormatFlags LtrFlags =
            TextFormatFlags.Left | TextFormatFlags.WordBreak |
            TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding |
            TextFormatFlags.PreserveGraphicsClipping | TextFormatFlags.PreserveGraphicsTranslateTransform;

        private const int Pad = 16;
        private const int ItemPadX = 14;   // حاشية فقاعة 14x10
        private const int ItemPadY = 10;
        private const int CopyWidth = 30; // قرص نسخ أيقونة فقط
        private const int CopyHeight = 24;
        private const int ScrollWidth = 8; // شريط تمرير 8px يسارًا
        private const int MaxItems = 500;

        private int _scrollValue = 0;
        private bool _scrollHover = false;
        private bool _scrollDragging = false;
        private int _scrollDragOffset = 0;
        private List<ChatItem> _items = new List<ChatItem>();
        private int _totalHeight = 0;
        private int _layoutWidth = -1;
        private MaterialTokens _tokens = MaterialTokens.Light();
        private readonly Dictionary<int, SolidBrush> _brushCache = new Dictionary<int, SolidBrush>();
        private int _hoverItem = -1;
        private int _hoverHit = 0; // 1=نسخ 2=حفظ
        private int _pressedItem = -1;
        private int _pressedHit = 0;

        public Action<string> CopyHandler;
        public Action<string, string> SaveFileHandler;

        public VirtualChatControl()
        {
            // رسم يدوي فيزيائي بالكامل (شريط تمرير يسارًا، ترويسة يمينًا):
            // RightToLeft=No حتى لا يعكس الإطار أي إحداثي أو شريط تمرير.
            RightToLeft = RightToLeft.No;
            SetStyle(ControlStyles.AllPaintingInWmPaint |
                ControlStyles.UserPaint | ControlStyles.ResizeRedraw | ControlStyles.Selectable, true);
            DoubleBuffered = false; // تخزين يدوي في OnPaint بدل التركيب
            SetStyle(ControlStyles.AllPaintingInWmPaint, true);
            TabStop = true;
            AccessibleName = "المحادثة";
            AccessibleRole = AccessibleRole.List;
            // شريط تمرير مرسوم يدويًا على اليسار الفيزيائي (اتفاق RTL):
            // VScrollBar الأصلي فاتح اللون دائمًا ولا يُلوَّن في WinForms،
            // فاستُبدل بمسار/مقبض مدورين بألوان التوكنات (سحب + نقر صفحة).
        }


        protected override CreateParams CreateParams
        {
            get
            {
                CreateParams cp = base.CreateParams;
                cp.Style &= ~0x00800000;   // WS_BORDER
                cp.Style &= ~0x00400000;   // WS_DLGFRAME
                cp.ExStyle &= ~0x00000200; // WS_EX_CLIENTEDGE
                cp.ExStyle &= ~0x00020000; // WS_EX_STATICEDGE
                cp.ExStyle &= ~0x00000100; // WS_EX_WINDOWEDGE
                cp.ExStyle &= ~0x00000001; // WS_EX_DLGMODALFRAME
                cp.ExStyle &= ~0x02000000; // WS_EX_COMPOSITED: خط رمادي أعلى/يسار
                return cp;
            }
        }

        // لا منطقة غير عميلة: خط رمادي أعلى حدود المحادثة كما في البطاقات
        protected override void WndProc(ref Message m)
        {
            if (m.Msg == 0x0083 || m.Msg == 0x0085) return; // WM_NCCALCSIZE / WM_NCPAINT
            base.WndProc(ref m);
        }

        protected override void OnPaintBackground(PaintEventArgs e)
        {
            e.Graphics.FillRectangle(Brush(_tokens.ChatBg), ClientRectangle);
        }

        public void SetTheme(MaterialTokens tokens)
        {
            _tokens = tokens;
            // فرش مخزنة تُحرر وتُعاد عند تبديل السمة، لا تسريب مقابض
            foreach (SolidBrush b in _brushCache.Values) b.Dispose();
            _brushCache.Clear();
            BackColor = tokens.ChatBg;
            Invalidate();
        }

        private SolidBrush Brush(Color color)
        {
            SolidBrush b;
            if (!_brushCache.TryGetValue(color.ToArgb(), out b))
            {
                b = new SolidBrush(color);
                _brushCache[color.ToArgb()] = b;
            }
            return b;
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                foreach (SolidBrush b in _brushCache.Values) b.Dispose();
                _brushCache.Clear();
            }
            base.Dispose(disposing);
        }

        // عمود رسائل أقصاه 760 موسّطًا في منطقة المحادثة
        private int ContentWidth
        {
            get
            {
                int w = ClientSize.Width - ScrollWidth - Pad * 2;
                if (w > Ui.S(760)) w = Ui.S(760);
                return w < 160 ? 160 : w;
            }
        }

        private int ColumnX
        {
            get
            {
                int x = ScrollWidth + (ClientSize.Width - ScrollWidth - ContentWidth) / 2;
                return x < ScrollWidth + Pad ? ScrollWidth + Pad : x;
            }
        }

        public bool IsAtBottom
        {
            get
            {
                int max = MaxScroll;
                return max <= 0 || _scrollValue >= max - 4;
            }
        }

        private int MaxScroll
        {
            get
            {
                int max = _totalHeight + Pad * 2 - ClientSize.Height;
                return max < 0 ? 0 : max;
            }
        }

        // استبدال العناصر مع حفظ موضع التمرير ما لم يكن المستخدم عند الأسفل
        public void SetItems(List<ChatItem> items)
        {
            bool wasAtBottom = IsAtBottom;
            int saved = _scrollValue;
            if (items.Count > MaxItems)
                items = items.GetRange(items.Count - MaxItems, MaxItems);
            _items = items;
            _layoutWidth = -1;
            Relayout();
            if (wasAtBottom) ScrollToBottom();
            else SetScrollValue(saved);
            Invalidate();
        }

        public void ScrollToBottom()
        {
            SetScrollValue(MaxScroll);
        }

        private void SetScrollValue(int value)
        {
            int max = MaxScroll;
            if (value > max) value = max;
            if (value < 0) value = 0;
            _scrollValue = value;
            Invalidate();
        }

        private Rectangle ScrollThumbRect()
        {
            int trackH = ClientSize.Height - 8;
            int content = _totalHeight + Pad * 2;
            if (trackH <= 0 || content <= ClientSize.Height || MaxScroll <= 0)
                return Rectangle.Empty;
            int thumbH = trackH * ClientSize.Height / content;
            if (thumbH < 36) thumbH = 36;
            if (thumbH > trackH) thumbH = trackH;
            int y = 4 + (trackH - thumbH) * _scrollValue / MaxScroll;
            return new Rectangle(1, y, ScrollWidth - 2, thumbH);
        }

        private void DrawScrollbar(Graphics g)
        {
            Rectangle thumb = ScrollThumbRect();
            if (thumb.IsEmpty) return;
            // مقبض فقط بلا مسار كامل الارتفاع (كان يبدو خطًا عموديًا)
            // مقبض مرئي في الفاتح: Border كان شبه مختفٍ فوق ChatBg،
            // فالأساس SecondaryText بشفافية 150 والتحويم/السحب كامل
            Color thumbColor = Focused && ShowFocusCues ? _tokens.Primary
                : (_scrollHover || _scrollDragging)
                ? _tokens.SecondaryText
                : MaterialTokens.WithAlpha(_tokens.SecondaryText, 150);
            using (System.Drawing.Drawing2D.GraphicsPath path = MaterialDraw.RoundedRect(thumb, 3))
                g.FillPath(Brush(thumbColor), path);
        }

        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            // إعادة القياس مؤجلة (debounce في النموذج) حتى لا تُقاس 500 رسالة
            // مع كل بكسل سحب؛ هنا قصّ قيمة التمرير وإعادة رسم فقط.
            SetScrollValue(_scrollValue);
        }

        // كسر الرموز الطويلة بلا مسافات (روابط/بصمات 4000 حرف) يدويًا إلى
        // مقاطع مقاسة بعرض السطر، فتلتف بدل تجاوز البطاقة. النص الأصلي
        // للنسخ لا يتغير؛ هذا نص العرض فقط.
        private static string BreakLongTokens(string text, int width, Font font, TextFormatFlags flags)
        {
            if (string.IsNullOrEmpty(text) || width < 40) return text == null ? "" : text;
            string[] lines = text.Replace("\r\n", "\n").Replace("\r", "\n").Split('\n');
            StringBuilder result = new StringBuilder(text.Length + 64);
            for (int li = 0; li < lines.Length; li++)
            {
                if (li > 0) result.Append("\r\n");
                string line = lines[li];
                int i = 0;
                while (i < line.Length)
                {
                    int space = line.IndexOf(' ', i);
                    int tokenEnd = space < 0 ? line.Length : space;
                    string token = line.Substring(i, tokenEnd - i);
                    if (token.Length > 0 &&
                        TextRenderer.MeasureText(token, font, new Size(int.MaxValue, int.MaxValue), flags).Width > width)
                    {
                        int pos = 0;
                        while (pos < token.Length)
                        {
                            int fit = FitChars(token, pos, width, font, flags);
                            if (fit <= 0) fit = 1;
                            if (pos > 0) result.Append("\r\n");
                            result.Append(token.Substring(pos, fit));
                            pos += fit;
                        }
                    }
                    else
                    {
                        result.Append(token);
                    }
                    if (space < 0) break;
                    result.Append(' ');
                    i = space + 1;
                }
            }
            return result.ToString();
        }

        private static int FitChars(string token, int start, int width, Font font, TextFormatFlags flags)
        {
            int lo = 1, hi = token.Length - start, best = 1;
            while (lo <= hi)
            {
                int mid = (lo + hi) / 2;
                int w = TextRenderer.MeasureText(
                    token.Substring(start, mid), font,
                    new Size(int.MaxValue, int.MaxValue), flags).Width;
                if (w <= width) { best = mid; lo = mid + 1; }
                else hi = mid - 1;
            }
            return best;
        }

        private static int MeasureHeight(string displayText, int width, Font font, TextFormatFlags flags)
        {
            if (string.IsNullOrEmpty(displayText)) return 0;
            Size size = TextRenderer.MeasureText(
                displayText, font, new Size(width, int.MaxValue), flags);
            return size.Height;
        }

        private static int LongestLineWidth(string text, Font font, TextFormatFlags flags)
        {
            if (string.IsNullOrEmpty(text)) return 0;
            int best = 0;
            string[] lines = text.Replace("\r\n", "\n").Replace("\r", "\n").Split('\n');
            foreach (string line in lines)
            {
                int w = TextRenderer.MeasureText(line, font,
                    new Size(int.MaxValue, int.MaxValue), flags).Width;
                if (w > best) best = w;
            }
            return best;
        }

        // سطر ترويسة واحد مدمج: مرسل/نوع + وقت فقط. من SubHeader
        // (#101 · مغلقة · 2026-12-29 22:10) نأخذ الوقت HH:mm وحده،
        // أو المقطع الأخير إن لم يكن تاريخًا (PowerShell)، ونحذف
        // رقم القضية/الحالة من الفقاعة (يبقيان في الطابور).
        private static string CompactSubHeader(string subHeader)
        {
            if (string.IsNullOrEmpty(subHeader)) return "";
            string[] parts = subHeader.Split(new string[] { " \u00B7 " },
                StringSplitOptions.None);
            string last = parts[parts.Length - 1].Replace("\u200E", "").Trim();
            if (last.Length == 16 && last[4] == '-' && last[7] == '-' &&
                last[10] == ' ' && last[13] == ':')
                return last.Substring(11); // HH:mm
            if (last == "مغلقة" || last == "مفتوحة") return "";
            return last;
        }

        private int NaturalItemWidth(ChatItem item, Font bodyFont, Font codeFont,
            Font subHeaderFont, Font mutedFont)
        {
            int best = 0;
            string compact = CompactSubHeader(item.SubHeader);
            int header = LongestLineWidth(item.Header,
                FontCache.GetSemibold(10f), ArabicFlags) +
                (compact.Length > 0
                    ? LongestLineWidth(compact, subHeaderFont, ArabicFlags) + 10 : 0) +
                CopyWidth + 8;
            if (header > best) best = header;
            int body = LongestLineWidth(item.Body,
                item.BodyIsCode ? codeFont : bodyFont,
                item.BodyIsCode ? LtrFlags : ArabicFlags) + (item.BodyIsCode ? 16 : 0);
            if (body > best) best = body;
            int extra = LongestLineWidth(item.Extra,
                item.ExtraIsCode ? codeFont : bodyFont,
                item.ExtraIsCode ? LtrFlags : ArabicFlags) + (item.ExtraIsCode ? 16 : 0);
            if (extra > best) best = extra;
            int secondary = LongestLineWidth(item.Secondary, mutedFont, ArabicFlags);
            if (secondary > best) best = secondary;
            if (item.Kind == ChatItemKind.File && best < 112) best = 112;
            return best + ItemPadX * 2 + 2;
        }

        // قياس كل العناصر عند العرض الحالي بنفس أعلام الرسم
        public void Relayout()
        {
            bool wasAtBottom = IsAtBottom; // الفتح/التكبير يبقى عند الأحدث
            int width = ContentWidth;
            if (width == _layoutWidth && _totalHeight > 0)
            {
                SetScrollValue(_scrollValue);
                return;
            }
            _layoutWidth = width;
            // خط السطر الثاني نفسه المرسوم به في DrawItem (8.5 عادي)،
            // لا خط العنوان 10: القياس بغير خط الرسم يزيح الارتفاع
            Font subHeaderFont = FontCache.Get("Segoe UI", 8.5f, false);
            Font bodyFont = FontCache.Get("Segoe UI", 10.5f, false);
            Font codeFont = FontCache.Get("Consolas", 9.75f, false);
            Font mutedFont = FontCache.Get("Segoe UI", 9f, false);
            int total = 0;
            bool havePrev = false;
            ChatSender prevSender = ChatSender.Neutral;
            ChatItem prevItem = null;
            foreach (ChatItem item in _items)
            {
                // الإسناد من Sender الصريح فقط (حقل sender)، لا من النوع:
                // شريف يسارًا، دان يمينًا مع صورة 36، والمحايد (قديم/مجهول)
                // يمينًا بلا صورة وبفقاعة سطحية واسم المؤلف في الترويسة.
                // سقف العرض: غير الطرفية min(560, 72% العمود) للجميع،
                // والطرفية (أمر/كود) تبقى حتى 560. حد أدنى 96.
                // تجميع: نفس المرسل خلال 5 دقائق ورسائل كلام فقط؛
                // ترويسات الأوامر/الكود/الملفات لا تُجمّع أبدًا
                item.Grouped = havePrev && prevItem != null &&
                    item.Kind == ChatItemKind.Chat &&
                    prevItem.Kind == ChatItemKind.Chat &&
                    item.Sender != ChatSender.Neutral &&
                    item.Sender == prevSender &&
                    item.TimeUtc != DateTime.MinValue &&
                    prevItem.TimeUtc != DateTime.MinValue &&
                    (item.TimeUtc - prevItem.TimeUtc).TotalMinutes >= 0 &&
                    (item.TimeUtc - prevItem.TimeUtc).TotalMinutes <= 5;
                item.ShowAvatar = item.Sender == ChatSender.Dan &&
                    item.Kind != ChatItemKind.Empty && !item.Grouped;
                item.GapBefore = (!havePrev ? 0 : (item.Grouped ? 3 : (item.Sender == prevSender ? 4 : 10))) +
                    item.ExtraGapBefore;
                havePrev = true;
                prevSender = item.Sender;
                prevItem = item;
                bool terminalItem = item.Kind == ChatItemKind.Command ||
                    item.Kind == ChatItemKind.Code;
                int cap = terminalItem ? Ui.S(560)
                    : Math.Min(Ui.S(560), width * 72 / 100);
                if (item.Kind == ChatItemKind.Empty)
                {
                    item.BubbleWidth = width;
                    item.BubbleOffset = 0;
                }
                else if (item.Sender == ChatSender.Sherif)
                {
                    item.BubbleWidth = Math.Min(cap, width);
                    if (item.BubbleWidth < Ui.S(96)) item.BubbleWidth = Math.Min(width, Ui.S(96));
                    item.BubbleOffset = 0; // يسارًا فيزيائيًا
                }
                else if (item.Sender == ChatSender.Dan)
                {
                    int avail = width - Ui.S(36) - 8; // مكان الصورة يمينًا
                    item.BubbleWidth = Math.Min(cap, avail);
                    if (item.BubbleWidth < Ui.S(96)) item.BubbleWidth = Math.Min(avail, Ui.S(96));
                    item.BubbleOffset = avail - item.BubbleWidth;
                }
                else
                {
                    // محايد: يمينًا ملاصقًا لحافة العمود، بلا مكان صورة
                    item.BubbleWidth = Math.Min(cap, width);
                    if (item.BubbleWidth < Ui.S(96)) item.BubbleWidth = Math.Min(width, Ui.S(96));
                    item.BubbleOffset = width - item.BubbleWidth;
                }
                // فقاعة تحتضن نصها (Telegram/WhatsApp): العرض الطبيعي
                // لأطول سطر صريح، بسقف cap وحد أدنى حسب النوع، فلا
                // فقاعة عريضة فارغة لرسالة قصيرة ولا التفاف زائد.
                if (item.Kind != ChatItemKind.Empty)
                {
                    int natural = NaturalItemWidth(item, bodyFont, codeFont,
                        subHeaderFont, mutedFont);
                    int minW = terminalItem ? Ui.S(420)
                        : item.Kind == ChatItemKind.File ? Ui.S(360) : Ui.S(96);
                    int hug = Math.Min(item.BubbleWidth, Math.Max(minW, natural));
                    if (hug < item.BubbleWidth)
                    {
                        if (item.Sender == ChatSender.Dan || item.Sender == ChatSender.Neutral)
                            item.BubbleOffset += item.BubbleWidth - hug;
                        item.BubbleWidth = hug;
                    }
                }
                int textWidth = item.BubbleWidth - ItemPadX * 2;
                int headerWidth = textWidth - CopyWidth - 8;
            if (item.Grouped) headerWidth = textWidth; // بلا ترويسة مجمّعة
                if (headerWidth < 80) headerWidth = 80;
                if (item.Kind == ChatItemKind.Empty)
                {
                    // قياس بعرض بطاقة الحالة الفارغة الداخلي نفسه الذي
                    // يُرسم به، لا بعرض العمود الكامل
                    int cardW = Math.Min(Ui.S(420), width - 32);
                    if (cardW < 200) cardW = Math.Min(width, 200);
                    headerWidth = cardW - 32;
                    if (headerWidth < 120) headerWidth = 120;
                    textWidth = headerWidth;
                }
                Font titleFont = FontCache.GetSemibold(10f);
                Font headerFontUsed = item.Kind == ChatItemKind.Empty
                    ? FontCache.Get("Segoe UI", 13f, true) : titleFont;
                // ترويسة سطر واحد: مرسل/نوع بخط أوضح وبجانبه الوقت
                // صغيرًا هادئًا، وقرص نسخ أيقونة فقط في الطرف المقابل
                item.DisplaySubHeader = item.Kind == ChatItemKind.Empty
                    ? "" : CompactSubHeader(item.SubHeader);
                item.SubHeaderWidth = item.DisplaySubHeader.Length == 0 ? 0
                    : TextRenderer.MeasureText(item.DisplaySubHeader, subHeaderFont,
                        new Size(int.MaxValue, int.MaxValue), ArabicFlags).Width;
                item.SubHeaderHeight = 0; // لا سطر ثانٍ أبدًا
                int headerAvail = headerWidth -
                    (item.SubHeaderWidth > 0 ? item.SubHeaderWidth + 10 : 0);
                if (headerAvail < 60) headerAvail = 60;
                item.DisplayHeader = BreakLongTokens(item.Header, headerAvail,
                    headerFontUsed, ArabicFlags);
                item.HeaderLineHeight = MeasureHeight(item.DisplayHeader, headerAvail,
                    headerFontUsed, ArabicFlags);
                item.HeaderTextWidth = LongestLineWidth(item.DisplayHeader,
                    headerFontUsed, ArabicFlags);
                item.HeaderHeight = item.Grouped ? 0
                    : item.Kind == ChatItemKind.Empty
                    ? item.HeaderLineHeight
                    : Math.Max(CopyHeight, item.HeaderLineHeight);
                Font bf = item.BodyIsCode ? codeFont : bodyFont;
                TextFormatFlags bflags = item.BodyIsCode ? LtrFlags : ArabicFlags;
                int bodyWidth = item.BodyIsCode ? textWidth - 16 : textWidth;
                item.DisplayBody = BreakLongTokens(item.Body, bodyWidth, bf, bflags);
                item.BodyHeight = MeasureHeight(item.DisplayBody, bodyWidth, bf, bflags);
                if (item.BodyIsCode && item.BodyHeight > 0) item.BodyHeight += 16;
                Font ef = item.ExtraIsCode ? codeFont : bodyFont;
                TextFormatFlags eflags = item.ExtraIsCode ? LtrFlags : ArabicFlags;
                int extraWidth = item.ExtraIsCode ? textWidth - 16 : textWidth;
                item.DisplayExtra = BreakLongTokens(item.Extra, extraWidth, ef, eflags);
                item.ExtraHeight = MeasureHeight(item.DisplayExtra, extraWidth, ef, eflags);
                if (item.ExtraIsCode && item.ExtraHeight > 0) item.ExtraHeight += 16;
                item.DisplaySecondary = BreakLongTokens(item.Secondary, textWidth, mutedFont, ArabicFlags);
                item.SecondaryHeight = MeasureHeight(item.DisplaySecondary, textWidth, mutedFont, ArabicFlags);

                int y = ItemPadY;
                // زر النسخ يسارًا فيزيائيًا (الترويسة يمينًا في RTL)؛
                // الحالة الفارغة بلا زر ولا صندوق
                item.CopyRect = item.Kind == ChatItemKind.Empty || item.Grouped
                    ? Rectangle.Empty
                    : new Rectangle(ItemPadX, y, CopyWidth, CopyHeight);
                y += item.Grouped ? 0 : item.HeaderHeight + 5;
                if (item.BodyHeight > 0) y += item.BodyHeight + 8;
                if (item.Kind == ChatItemKind.File)
                {
                    item.SaveRect = new Rectangle(ItemPadX, y, 112, 32);
                    y += 32 + 8;
                }
                else item.SaveRect = Rectangle.Empty;
                if (item.ExtraHeight > 0) y += item.ExtraHeight + 8;
                if (item.SecondaryHeight > 0) y += item.SecondaryHeight + 8;
                item.Height = y - 8 + ItemPadY;
                if (item.Kind == ChatItemKind.Empty && _items.Count == 1)
                {
                    int fill = ClientSize.Height - Pad * 2;
                    if (item.Height < fill) item.Height = fill;
                }
                total += item.GapBefore + item.Height;
            }
            _totalHeight = total;
            if (wasAtBottom) ScrollToBottom();
            else SetScrollValue(_scrollValue);
            Invalidate();
        }

        // عرض تجريبي فقط: hover مرئي على فقاعة للقطة المختبر
        public void SetDemoHover(int index)
        {
            _hoverItem = index; _hoverHit = 1; Invalidate();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            // تخزين مزدوج BufferedGraphics (نص ClearType سليم؛ صورة
            // نقطية خاصة شوّهت العربية). الحافة السوداء نصف الشفافة
            // 1px أعلى/يسار (مقاسة 124,125,127 فوق ChatBg) تُعالج
            // من مصدرها بإطفاء DoubleBuffered عن لوحتي الفاصل،
            // ويُعاد طلاء الصف/العمود الأول بلون الخلفية حزام أمان:
            // لا محتوى هناك أصلًا (المقبض يبدأ x=1 وy=4).
            if (ClientSize.Width <= 0 || ClientSize.Height <= 0) return;
            using (BufferedGraphics buffer = BufferedGraphicsManager.Current.Allocate(
                e.Graphics, ClientRectangle))
            {
                MaterialDraw.Prepare(buffer.Graphics);
                PaintContent(buffer.Graphics);
                buffer.Render(e.Graphics);
            }
            e.Graphics.FillRectangle(Brush(_tokens.ChatBg),
                0, 0, ClientSize.Width, 1);
            e.Graphics.FillRectangle(Brush(_tokens.ChatBg),
                0, 0, 1, ClientSize.Height);
        }

        private void PaintContent(Graphics g)
        {
            // خلفية معتمة دائمًا: لا تلطيخ نص عربي عند التمرير
            g.FillRectangle(Brush(_tokens.ChatBg), ClientRectangle);
            int itemX = ColumnX;
            int viewTop = _scrollValue;
            int viewBottom = viewTop + ClientSize.Height;
            int y = Pad;
            for (int i = 0; i < _items.Count; i++)
            {
                ChatItem item = _items[i];
                y += item.GapBefore;
                int top = y;
                int bottom = y + item.Height;
                y = bottom;
                if (bottom < viewTop) continue;          // فوق المرئي: لا رسم
                if (top > viewBottom) break;             // تحت المرئي: انتهى
                DrawItem(g, item, i, new Rectangle(itemX + item.BubbleOffset, top - viewTop, item.BubbleWidth, item.Height));
            }
            // رسائل قليلة: إرشاد هادئ تحت آخر كتلة حتى يبدو الفراغ
            // مقصودًا لا كتلة عائمة في خواء (الرسائل مثبتة أعلى)
            if (_items.Count > 0 && _items[0].Kind != ChatItemKind.Empty)
            {
                int contentBottom = Pad + _totalHeight - viewTop;
                if (ClientSize.Height - contentBottom > 140)
                {
                    string hint = "اكتب رسالة جديدة من الأسفل";
                    Font hintFont = FontCache.Get("Segoe UI", 9f, false);
                    Size hintSize = TextRenderer.MeasureText(hint, hintFont);
                    int pillW = hintSize.Width + 28;
                    int pillX = itemX + (ContentWidth - pillW) / 2;
                    int pillY = contentBottom + 28;
                    using (System.Drawing.Drawing2D.GraphicsPath pill =
                        MaterialDraw.RoundedRect(new Rectangle(pillX, pillY, pillW - 1, 27), 14))
                    {
                        g.FillPath(Brush(_tokens.Tonal), pill);
                        using (Pen pillBorder = new Pen(_tokens.Border, 1f))
                            g.DrawPath(pillBorder, pill);
                    }
                    TextRenderer.DrawText(g, hint, hintFont,
                        new Rectangle(pillX, pillY, pillW, 28), _tokens.SecondaryText,
                        TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter |
                        TextFormatFlags.RightToLeft | TextFormatFlags.NoPadding);
                }
            }
            DrawScrollbar(g); // التركيز يظهر بلون مقبض التمرير، لا مستطيل حول المحادثة
        }

        private void DrawItem(Graphics g, ChatItem item, int index, Rectangle rect)
        {
            if (item.Kind == ChatItemKind.Empty)
            {
                // حالة فارغة كبطاقة موسّطة: قرص صورة رمزية + عنوان + إرشاد،
                // بألوان التوكنات فقط، بدل نص وحيد في فراغ ضخم
                TextFormatFlags center = TextFormatFlags.RightToLeft |
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.WordBreak |
                    TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding;
                int cardW = Math.Min(Ui.S(420), rect.Width - 32);
                if (cardW < 200) cardW = Math.Min(rect.Width, 200);
                int disc = Ui.S(56);
                int cardH = 24 + disc + 12 + item.HeaderHeight + 8 + item.BodyHeight + 24;
                int cardX = rect.X + (rect.Width - cardW) / 2;
                int cardY = rect.Y + Math.Max(0, (rect.Height - cardH) / 2);
                Rectangle card = new Rectangle(cardX, cardY, cardW - 1, cardH - 1);
                using (System.Drawing.Drawing2D.GraphicsPath path =
                    MaterialDraw.RoundedRect(card, Ui.S(16)))
                {
                    g.FillPath(Brush(_tokens.Surface), path);
                    using (Pen border = new Pen(_tokens.Border, 1f))
                        g.DrawPath(border, path);
                }
                Rectangle discRect = new Rectangle(
                    cardX + (cardW - disc) / 2, cardY + 24, disc, disc);
                MaterialDraw.FillAvatarDisc(g, discRect, _tokens.AvatarStart,
                    _tokens.AvatarEnd, "د", 20f, _tokens.OnAvatar);
                int ty = discRect.Bottom + 12;
                TextRenderer.DrawText(g, item.DisplayHeader, FontCache.Get("Segoe UI", 13f, true),
                    new Rectangle(cardX + 16, ty, cardW - 32, item.HeaderHeight),
                    _tokens.Text, center);
                TextRenderer.DrawText(g, item.DisplayBody, FontCache.Get("Segoe UI", 10.5f, false),
                    new Rectangle(cardX + 16, ty + item.HeaderHeight + 8, cardW - 32, item.BodyHeight),
                    _tokens.SecondaryText, center);
                return;
            }
            bool terminal = item.Kind == ChatItemKind.Command || item.Kind == ChatItemKind.Code;
            // الطرفية تحتفظ بجسمها الداكن لأي مرسل (نصها فاتح)؛ غيرها:
            // شريف بلون فقاعتي، ودان/المحايد بسطحي. المحاذاة والصورة
            // وحدهما يفرقان دان عن المحايد، واسم المؤلف في الترويسة.
            Color fill = terminal ? _tokens.TerminalBody
                : item.Sender == ChatSender.Sherif ? _tokens.MyBubble : _tokens.Surface;
            int radius = Ui.S(terminal ? 12 : 16); // طرفية 12 / فقاعات 16
            Rectangle bubbleRect = new Rectangle(rect.X + 1, rect.Y + 1, rect.Width - 3, rect.Height - 3);
            // لا ظلال (حكم 4): حدود 1px في الوضعين
            using (System.Drawing.Drawing2D.GraphicsPath path = MaterialDraw.RoundedRect(bubbleRect, radius))
            {
                g.FillPath(Brush(fill), path);
                if (terminal)
                {
                    // رأس طرفية بلون مستقل، مقصوص داخل زوايا الجسم
                    System.Drawing.Drawing2D.GraphicsState state = g.Save();
                    try
                    {
                        g.SetClip(path);
                        g.FillRectangle(Brush(_tokens.TerminalHead),
                            new Rectangle(rect.X, rect.Y, rect.Width,
                                ItemPadY + item.HeaderHeight + 4));
                    }
                    finally { g.Restore(state); }
                }
                using (Pen border = new Pen(_tokens.Border, 1f))
                {
                    g.DrawPath(border, path);
                }
            }
            if (item.ShowAvatar)
            {
                int d = Ui.S(36);
                Rectangle avatarRect = new Rectangle(rect.Right + 8, rect.Y, d, d);
                MaterialDraw.FillAvatarDisc(g, avatarRect, _tokens.AvatarStart,
                    _tokens.AvatarEnd, "د", 13f, _tokens.OnAvatar);
            }
            int textX = rect.X + ItemPadX;
            int textWidth = rect.Width - ItemPadX * 2;
            int y = rect.Y + ItemPadY;

            // ترويسة سطر واحد مدمج محاذى يمينًا: مرسل/نوع ثم وقت
            // صغير هادئ يساره، وقرص نسخ أيقونة فقط أقصى اليسار
            int headerWidth = textWidth - CopyWidth - 8;
            int subW = item.SubHeaderWidth;
            int totalHeaderW = item.HeaderTextWidth + (subW > 0 ? subW + 10 : 0);
            int headerStartX = textX + CopyWidth + 8 +
                Math.Max(0, headerWidth - totalHeaderW);
            if (!item.Grouped && subW > 0)
                TextRenderer.DrawText(g, item.DisplaySubHeader,
                    FontCache.Get("Segoe UI", 8.5f, false),
                    new Rectangle(headerStartX, y + 2, subW, item.HeaderLineHeight),
                    terminal ? _tokens.TerminalMuted : _tokens.SecondaryText, ArabicFlags);
            Rectangle headerRect = new Rectangle(
                headerStartX + (subW > 0 ? subW + 10 : 0), y,
                item.HeaderTextWidth + 2, item.HeaderLineHeight);
            if (!item.Grouped)
                TextRenderer.DrawText(g, item.DisplayHeader, FontCache.GetSemibold(10f),
                    headerRect, terminal ? _tokens.TerminalText : _tokens.Text, ArabicFlags);
            if (item.CopyRect.Width > 0)
                DrawHitButton(g, new Rectangle(rect.X + item.CopyRect.X, rect.Y + item.CopyRect.Y,
                    item.CopyRect.Width, item.CopyRect.Height),
                    "", IconKind.Copy,
                    _hoverItem == index && _hoverHit == 1,
                    _pressedItem == index && _pressedHit == 1, terminal);
            y += item.Grouped ? 0 : item.HeaderHeight + 5;

            if (item.BodyHeight > 0)
            {
                DrawTextBlock(g, item.DisplayBody, item.BodyIsCode,
                    new Rectangle(textX, y, textWidth, item.BodyHeight), fill, terminal);
                y += item.BodyHeight + 8;
            }
            if (item.Kind == ChatItemKind.File)
            {
                DrawHitButton(g, new Rectangle(rect.X + item.SaveRect.X, rect.Y + item.SaveRect.Y,
                    item.SaveRect.Width, item.SaveRect.Height),
                    "حفظ نسخة", IconKind.Check,
                    _hoverItem == index && _hoverHit == 2,
                    _pressedItem == index && _pressedHit == 2, false);
                y += 32 + 8;
            }
            if (item.ExtraHeight > 0)
            {
                DrawTextBlock(g, item.DisplayExtra, item.ExtraIsCode,
                    new Rectangle(textX, y, textWidth, item.ExtraHeight), fill, terminal);
                y += item.ExtraHeight + 8;
            }
            if (item.SecondaryHeight > 0)
            {
                Color secondaryColor = _tokens.SecondaryText;
                if (terminal)
                {
                    secondaryColor = item.DisplaySecondary.IndexOf("(done)", StringComparison.Ordinal) >= 0
                        ? _tokens.TerminalSuccess
                        : (item.DisplaySecondary.IndexOf("(failed)", StringComparison.Ordinal) >= 0 ||
                           item.DisplaySecondary.IndexOf("(rejected)", StringComparison.Ordinal) >= 0)
                            ? _tokens.Danger : _tokens.TerminalText;
                }
                TextRenderer.DrawText(g, item.DisplaySecondary, FontCache.Get("Segoe UI", 9f, false),
                    new Rectangle(textX, y, textWidth, item.SecondaryHeight),
                    secondaryColor, ArabicFlags);
            }
        }

        private void DrawTextBlock(Graphics g, string text, bool code, Rectangle rect,
            Color bubbleFill, bool terminal)
        {
            if (code && !terminal)
            {
                // صندوق كود طرفي داخل بطاقة سطحية (نص خام) بزوايا 12
                using (System.Drawing.Drawing2D.GraphicsPath path = MaterialDraw.RoundedRect(
                    new Rectangle(rect.X, rect.Y, rect.Width - 1, rect.Height - 1), Ui.S(12)))
                {
                    g.FillPath(Brush(_tokens.TerminalBody), path);
                }
                TextRenderer.DrawText(g, text, FontCache.Get("Consolas", 9.75f, false),
                    new Rectangle(rect.X + 8, rect.Y + 8, rect.Width - 16, rect.Height - 16),
                    _tokens.TerminalText, LtrFlags);
            }
            else if (code)
            {
                // داخل الطرفية أصلًا: نص LTR مباشرة بلا صندوق داخلي
                TextRenderer.DrawText(g, text, FontCache.Get("Consolas", 9.75f, false),
                    new Rectangle(rect.X + 8, rect.Y + 8, rect.Width - 16, rect.Height - 16),
                    _tokens.TerminalText, LtrFlags);
            }
            else
            {
                // خلفية معتمة خلف النص العربي نفسه قبل رسمه
                g.FillRectangle(Brush(bubbleFill), rect);
                TextRenderer.DrawText(g, text, FontCache.Get("Segoe UI", 10.5f, false),
                    rect, _tokens.Text, ArabicFlags);
            }
        }

        private void DrawHitButton(Graphics g, Rectangle rect, string text, IconKind icon,
            bool hover, bool pressed, bool terminal)
        {
            Color fill = terminal ? _tokens.TerminalBody : _tokens.Tonal;
            Color fore = terminal ? _tokens.TerminalText : _tokens.SecondaryText;
            using (System.Drawing.Drawing2D.GraphicsPath path = MaterialDraw.RoundedRect(
                new Rectangle(rect.X, rect.Y, rect.Width - 1, rect.Height - 1), rect.Height / 2))
            {
                g.FillPath(Brush(fill), path);
                if (hover || pressed)
                {
                    using (SolidBrush overlay = new SolidBrush(
                        MaterialTokens.WithAlpha(fore, pressed ? 31 : 20)))
                    {
                        g.FillPath(overlay, path);
                    }
                }
                using (Pen border = new Pen(_tokens.Border, 1f))
                    g.DrawPath(border, path);
            }
            Font font = FontCache.Get("Segoe UI", 9f, false);
            Size textSize = text.Length == 0 ? Size.Empty
                : TextRenderer.MeasureText(text, font);
            int iconSize = 16;
            int gap = text.Length == 0 ? 0 : 6; // أيقونة فقط: موسّطة تمامًا
            int total = textSize.Width + iconSize + gap;
            int startX = rect.X + (rect.Width - total) / 2;
            // RTL: الأيقونة يمين النص؛ أيقونة النسخ وحدها أهدأ (ألفا 150)
            // في الراحة وتكمل عند التحويم/الضغط حتى لا تنافس الترويسة
            Color iconColor = icon == IconKind.Copy && text.Length == 0 &&
                !hover && !pressed
                ? MaterialTokens.WithAlpha(fore, 150) : fore;
            MaterialDraw.DrawIcon(g, icon,
                new Rectangle(startX + textSize.Width + gap, rect.Y + (rect.Height - iconSize) / 2, iconSize, iconSize),
                iconColor, true);
            if (text.Length > 0)
                TextRenderer.DrawText(g, text, font,
                    new Rectangle(startX, rect.Y + (rect.Height - textSize.Height) / 2, textSize.Width, textSize.Height),
                    fore, ArabicFlags);
        }

        private bool HitTest(Point point, out int itemIndex, out int hit)
        {
            itemIndex = -1;
            hit = 0;
            int itemX = ColumnX;
            int y = Pad - _scrollValue;
            for (int i = 0; i < _items.Count; i++)
            {
                ChatItem item = _items[i];
                y += item.GapBefore;
                Rectangle rect = new Rectangle(itemX + item.BubbleOffset, y, item.BubbleWidth, item.Height);
                if (rect.Contains(point))
                {
                    itemIndex = i;
                    if (item.CopyRect.Width > 0)
                    {
                        Rectangle copy = new Rectangle(rect.X + item.CopyRect.X, rect.Y + item.CopyRect.Y,
                            item.CopyRect.Width, item.CopyRect.Height);
                        if (copy.Contains(point)) { hit = 1; return true; }
                    }
                    if (item.Kind == ChatItemKind.File)
                    {
                        Rectangle save = new Rectangle(rect.X + item.SaveRect.X, rect.Y + item.SaveRect.Y,
                            item.SaveRect.Width, item.SaveRect.Height);
                        if (save.Contains(point)) { hit = 2; return true; }
                    }
                    return true;
                }
                y += item.Height;
                if (y > ClientSize.Height + Pad) break;
            }
            return false;
        }

        protected override void OnMouseEnter(EventArgs e)
        {
            base.OnMouseEnter(e);
            // عجلة الفأرة تصل للعنصر المركّز فقط في WinForms: خذ التركيز
            // عند دخول المؤشر حتى تعمل العجلة، دون سرقته من خانة كتابة
            // (نص/قائمة) يكتب فيها شريف الآن؛ النقر يركّز دائمًا (أدناه).
            Form form = FindForm();
            Control active = form == null ? null : form.ActiveControl;
            if (!Focused && !(active is TextBox) && !(active is ComboBox)) Focus();
        }

        protected override void OnGotFocus(EventArgs e) { base.OnGotFocus(e); Invalidate(); }
        protected override void OnLostFocus(EventArgs e) { base.OnLostFocus(e); Invalidate(); }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (e.Button == MouseButtons.Left && e.X >= ScrollWidth + 4)
            {
                int index, hit;
                if (HitTest(e.Location, out index, out hit) && hit > 0)
                {
                    _pressedItem = index;
                    _pressedHit = hit;
                    Invalidate();
                }
            }
            Rectangle thumb = ScrollThumbRect();
            if (e.Button == MouseButtons.Left && e.X < ScrollWidth + 4 && !thumb.IsEmpty)
            {
                if (e.Y >= thumb.Y && e.Y < thumb.Y + thumb.Height)
                {
                    _scrollDragging = true;
                    _scrollDragOffset = e.Y - thumb.Y;
                    Capture = true;
                }
                else
                {
                    SetScrollValue(_scrollValue + (e.Y < thumb.Y ? -ClientSize.Height : ClientSize.Height));
                }
                Invalidate();
            }
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            if (_pressedHit > 0) { _pressedItem = -1; _pressedHit = 0; Invalidate(); }
            if (_scrollDragging)
            {
                _scrollDragging = false;
                Capture = false;
                Invalidate();
            }
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            if (_scrollDragging)
            {
                Rectangle thumb = ScrollThumbRect();
                int trackH = ClientSize.Height - 8;
                int range = trackH - thumb.Height;
                if (range > 0 && MaxScroll > 0)
                    SetScrollValue((e.Y - _scrollDragOffset - 4) * MaxScroll / range);
                return;
            }
            bool overScroll = e.X < ScrollWidth + 4 && !ScrollThumbRect().IsEmpty;
            if (overScroll != _scrollHover) { _scrollHover = overScroll; Invalidate(); }
            int index, hit;
            HitTest(e.Location, out index, out hit);
            if (index != _hoverItem || hit != _hoverHit)
            {
                _hoverItem = index;
                _hoverHit = hit;
                Cursor = hit > 0 ? Cursors.Hand : Cursors.Default;
                Invalidate();
            }
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            _scrollHover = false;
            _hoverItem = -1;
            _hoverHit = 0;
            _pressedItem = -1;
            _pressedHit = 0;
            Cursor = Cursors.Default;
            Invalidate();
            base.OnMouseLeave(e);
        }

        protected override void OnMouseClick(MouseEventArgs e)
        {
            base.OnMouseClick(e);
            Focus();
            if (e.X < ScrollWidth + 4) return;
            int index, hit;
            if (!HitTest(e.Location, out index, out hit) || hit == 0) return;
            ChatItem item = _items[index];
            if (hit == 1 && CopyHandler != null) CopyHandler(item.CopyText);
            else if (hit == 2 && SaveFileHandler != null) SaveFileHandler(item.FileName, item.FileBase64);
        }

        protected override void OnMouseDoubleClick(MouseEventArgs e)
        {
            base.OnMouseDoubleClick(e);
            int index, hit;
            if (!HitTest(e.Location, out index, out hit) || hit != 0) return;
            ChatItem item = _items[index];
            // النص المرسوم غير قابل للتحديد: نافذة نص للقراءة فقط للتحديد/النسخ
            using (Form dialog = new Form())
            {
                dialog.Text = "نص الرسالة (للقراءة والنسخ)";
                dialog.Size = new Size(640, 480);
                dialog.StartPosition = FormStartPosition.CenterParent;
                dialog.RightToLeft = item.BodyIsCode ? RightToLeft.No : RightToLeft.Yes;
                TextBox box = new TextBox();
                box.Multiline = true;
                box.ReadOnly = true;
                box.ScrollBars = ScrollBars.Both;
                box.WordWrap = !item.BodyIsCode;
                box.Dock = DockStyle.Fill;
                box.Font = item.BodyIsCode
                    ? FontCache.Get("Consolas", 9.75f, false)
                    : FontCache.Get("Segoe UI", 10.5f, false);
                box.RightToLeft = item.BodyIsCode ? RightToLeft.No : RightToLeft.Yes;
                box.Text = item.CopyText;
                dialog.Controls.Add(box);
                dialog.ShowDialog(this);
            }
        }

        protected override void OnMouseWheel(MouseEventArgs e)
        {
            base.OnMouseWheel(e);
            int delta = e.Delta / 120 * 120;
            if (delta == 0) delta = e.Delta > 0 ? 40 : -40;
            SetScrollValue(_scrollValue - delta);
        }

        protected override bool IsInputKey(Keys keyData)
        {
            if (keyData == Keys.PageUp || keyData == Keys.PageDown ||
                keyData == Keys.Home || keyData == Keys.End ||
                keyData == Keys.Up || keyData == Keys.Down)
                return true;
            return base.IsInputKey(keyData);
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            int page = Math.Max(40, ClientSize.Height - 40);
            if (e.KeyCode == Keys.PageDown) { SetScrollValue(_scrollValue + page); e.Handled = true; }
            else if (e.KeyCode == Keys.PageUp) { SetScrollValue(_scrollValue - page); e.Handled = true; }
            else if (e.KeyCode == Keys.Home) { SetScrollValue(0); e.Handled = true; }
            else if (e.KeyCode == Keys.End) { ScrollToBottom(); e.Handled = true; }
            else if (e.KeyCode == Keys.Down) { SetScrollValue(_scrollValue + 40); e.Handled = true; }
            else if (e.KeyCode == Keys.Up) { SetScrollValue(_scrollValue - 40); e.Handled = true; }
            base.OnKeyDown(e);
        }
    }

    internal sealed class MainForm : Form
    {
        private const int MaxFileBytes = 30720; // 30 كيلوبايت، نفس حد النواة
        private const int PollIntervalSeconds = 20;

        private readonly string _baseDir;
        // لا JavaScriptSerializer مشترك بين الخيوط: كل عملية تنشئ واحدًا (JsonUtil.Create)
        private string _owner = "";
        private string _repo = "";
        private string _workdir = "";
        private string _token = null; // في الذاكرة فقط، لا يُكتب ولا يُعرض
        private string _startupError = "";
        private bool _dark = false; // الافتراضي فاتح
        private readonly bool _demo; // وضع عرض تجريبي: بيانات عينة فقط، لا توكن/شبكة/تنفيذ
        private readonly bool _demoEmpty; // --demo-empty: عينة الحالة الفارغة (فاتح)
        private readonly string _demoVariant; // حالة عرض إضافية أو فارغ
        private static readonly MaterialTokens LightTokens = MaterialTokens.Light();
        private static readonly MaterialTokens DarkTokens = MaterialTokens.Dark();
        private MaterialTokens Tokens { get { return _dark ? DarkTokens : LightTokens; } }
        private string _mode = "chat";

        private SplitContainer _split;
        private TableLayoutPanel _sidebarTable;
        private VirtualChatControl _chat;
        private DotControl _statusDot;
        private Label _statusText;
        private WrappedLabel _statusDetail;
        private WrappedLabel _deviceText;
        private WrappedLabel _workdirText;
        private WrappedLabel _deviceNote;
        private Label _heartbeatLabel;
        private Label _lastCheckLabel;
        private Label _headerCheckLabel;
        private ListBox _queueList;
        private Label _queueEmpty;
        private bool _statusDetailIsError = false;
        private ListBox _logList;
        private ToolTip _logTip;
        private int _logTipIndex = -1;
        private MaterialButton _themeBtn;

        private Panel _approvalHost;
        private RoundedPanel _approvalPanel;
        private bool _syncingApprovalHost = false; // حارس إعادة دخول المزامنة
        private Label _approvalTitle;
        private WrappedLabel _approvalBody;
        private WrappedLabel _approvalCommand; // الأمر الدقيق ومساراته LTR
        private Panel _approvalCommandHost;
        private Panel _approvalBodyHost;
        private Label _approvalCountdown;
        private MaterialButton _approveBtn;
        private MaterialButton _rejectBtn;
        private string _approvalNonce = null;
        private string _approvalCommandHash = "";
        private DateTime _approvalExpiresUtc = DateTime.MinValue;
        private bool _approvalDecided = false;

        private MaterialButton _chipChat;
        private MaterialButton _chipCommand;
        private MaterialButton _chipCode;
        private Panel _commandPanel;
        private Panel _codePanel;
        private ComboBox _actionCombo;
        private TextBox _argsInput;
        private Label _argsHint;
        private TextBox _codeTitle;
        private TextBox _codeLang;
        private TextBox _input;
        private PlaceholderControl _inputPlaceholder;
        private bool _inputFocused = false;
        private MaterialButton _attachBtn;
        private MaterialButton _sendBtn;
        private RoundedPanel _attachChip;
        private WrappedLabel _attachLabel;
        private WrappedLabel _composerStatus;
        private bool _composerStatusIsError = false;

        private string _attachName = "";
        private byte[] _attachBytes = null;

        private readonly System.Windows.Forms.Timer _pollTimer = new System.Windows.Forms.Timer();
        private readonly System.Windows.Forms.Timer _heartbeatTimer = new System.Windows.Forms.Timer();
        private readonly System.Windows.Forms.Timer _approvalTimer = new System.Windows.Forms.Timer();
        private readonly System.Windows.Forms.Timer _logTimer = new System.Windows.Forms.Timer();
        private readonly System.Windows.Forms.Timer _approveEnableTimer = new System.Windows.Forms.Timer();
        private readonly System.Windows.Forms.Timer _resizeTimer = new System.Windows.Forms.Timer();
        private bool _closing = false;
        private int _pollFailures = 0;
        private DateTime _pollBackoffUntilUtc = DateTime.MinValue;

        private int _polling = 0;
        private int _pollSucceededOnce = 0; // أول استطلاع: قائمة القضايا فقط
        private bool _showPollStage = true; // مرحلة الاتصال تظهر أول مرة وبعد خطأ فقط
        private int _sending = 0;
        private readonly object _apiGate = new object(); // طلب GitHub واحد في كل مرة
        private string _issuesETag = "";
        private List<IssueModel> _issues = new List<IssueModel>();
        private readonly Dictionary<long, string> _commentCacheKey = new Dictionary<long, string>();
        private readonly Dictionary<long, List<CommentModel>> _commentCache = new Dictionary<long, List<CommentModel>>();
        private string _renderSignature = null; // sentinel مستحيل: أول عرض (حتى الفارغ) يُرسم حتمًا
        private DateTime _lastPollUtc = DateTime.MinValue;
        private string _lastLogText = "";
        private readonly List<WrappedLabel> _staticWrapped = new List<WrappedLabel>();

        private static readonly string[] AllowlistedActions = new string[]
        {
            "ping", "list", "tree", "find", "hash", "diskfree",
            "read-text", "copy", "move", "delete", "zip"
        };

        public MainForm(bool demo, bool demoDark, bool demoEmpty, string demoVariant)
        {
            Ui.Init();
            _demo = demo;
            _demoEmpty = demo && demoEmpty;
            _demoVariant = demo && demoVariant != null ? demoVariant : "";
            _dark = demo && demoDark;
            _baseDir = AppDomain.CurrentDomain.BaseDirectory;
            Text = demo
                ? "قناة دان — Dan Channel v1.2 — وضع عرض تجريبي"
                : "قناة دان — Dan Channel v1.2";
            Font = FontCache.Get("Segoe UI", 10.5f, false);
            // لا DoubleBuffered للنموذج: WS_EX_COMPOSITED كان يرسم حافة
            // سوداء نصف شفافة أعلى/يسار كل عنصر فرعي مركّب في اللقطات.
            // العناصر المخصصة مزدوجة التخزين بنفسها أصلًا.
            DoubleBuffered = false;
            // التخطيط فيزيائي يدوي بالكامل (شريط جانبي يمينًا، إرسال
            // يسارًا، موافقة يمينًا/رفض يسارًا، مشبك يمينًا). لذلك النموذج
            // وكل حاويات التخطيط RightToLeft=No: حاويات .NET (Table/Flow/
            // Split) تعكس الأعمدة واللوحات بنفسها عند Yes، فكانت ستنقلب
            // المواضع اليدوية لعكس التصميم. RightToLeft=Yes يُضبط صراحة
            // فقط على عناصر النص التي تحتاجه (إدخال عربي، أزرار، قائمة
            // الطابور)؛ الملصقات No مع TextAlign يمين فيزيائي صريح.
            RightToLeft = RightToLeft.No;
            // حد أدنى للارتفاع يحمي ميزانية الشريط الجانبي: ثابت
            // 544 (حشوة جدول 20 + صفوف 524) + صف أحداث 137 عند
            // عميل 681 (انظر BuildSidebar)، والمضيف Dock Fill
            // فيساوي ارتفاع العميل. إجمالي 720 يترك 76 للإطار/
            // العنوان (المعتاد ~39: عنوان ~31 + حد سفلي ~8)
            // فيبقى العميل ~681 عند الحد الأدنى.
            // وهو دون منطقة عمل 1366x768 (768 - 40 شريط مهام = 728،
            // والعميل مكبّرًا ~697) فلا يتجاوزها ولا يقصّه ويندوز.
            MinimumSize = new Size(900, 720);
            Size = new Size(1150, 720);
            if (_demo)
            {
                // العرض التجريبي يناسب شاشة المختبر/أي شاشة صغيرة بلا قصّ
                // الشريط الجانبي يمينًا (1150 أوسع من 1024 فيُقصّ).
                Rectangle work = Screen.PrimaryScreen.WorkingArea;
                MinimumSize = new Size(900, 660);
                Size = new Size(Math.Min(1150, work.Width - 16),
                    Math.Min(720, work.Height - 16));
            }
            StartPosition = FormStartPosition.CenterScreen;
            AcceptButton = null; // لا زر افتراضي أبدًا؛ عند طلب موافقة يصبح الرفض

            if (!_demo) LoadConfigAndToken(); // العرض: لا قراءة إعداد ولا توكن أصلًا
            BuildUi();
            ApplyTheme();
            UpdateChips();
            UpdateModePanels();
            if (_demo)
            {
                PopulateDemo();
            }
            else if (_startupError.Length > 0)
            {
                SetConnectionStatus(2, "تعذر البدء", _startupError, true);
                SetComposerStatus(_startupError, true);
                _sendBtn.Enabled = false;
            }
            else
            {
                SetConnectionStatus(0, "جارٍ الاتصال بالمستودع...",
                    "\u200E" + RepoLabel() + "\u200E\r\nالمرحلة: جلب قائمة القضايا...", false);
            }
            // سطر واحد لكل قيمة مع علامات اتجاه حول اللاتيني حتى لا
            // تختلط ترتيبات bidi؛ الالتفاف عند الطول فقط
            if (!_demo)
            {
                // التسمية عمود عربي يمينًا والقيمة معزولة LTR يسارًا (انظر
                // MakeDeviceRow): لا ترتيب bidi ملتبس داخل سطر واحد
                _deviceText.Text = RepoLabel(); // العمود نفسه عزل LTR؛ رموز العزل تُرسم صناديق منقطة
                _workdirText.Text = _workdir.Length > 0
                    ? _workdir : "غير مضبوط";
                // سطران بصريان فقط عند عرض البطاقة، بلا قصّ أسفلها
                _deviceNote.Text = "التنفيذ عند النواة فقط؛ النافذة للعرض والإرسال والموافقة.";
            }

            // الحالة الفارغة تُرسم فورًا: «لا رسائل بعد» أو بطاقة خطأ البدء،
            // لا فراغ صامت حتى أول استطلاع ناجح.
            if (!_demo) RenderIssues(true);
            LayoutStaticWrapped();
            if (!_demo)
            {
                WriteHeartbeat();
                RefreshLogTail();
            }
            _approveEnableTimer.Interval = 900; // زر الموافقة معطّل أول 900ms بعد ظهور البطاقة
            _approveEnableTimer.Tick += delegate
            {
                _approveEnableTimer.Stop();
                if (!_closing && _approvalPanel.Visible && !_approvalDecided && _approvalNonce != null &&
                    DateTime.UtcNow < _approvalExpiresUtc)
                    _approveBtn.Enabled = true;
            };
            _resizeTimer.Interval = 150; // debounce لإعادة قياس عناصر المحادثة عند تغيير الحجم
            _resizeTimer.Tick += delegate
            {
                _resizeTimer.Stop();
                Invalidate(true); // مسح شظايا ما قبل تغيير الحجم/التكبير
                if (_chat != null) _chat.Relayout();
                LayoutStaticWrapped();
                if (!_demo) RefreshLogTail(); // الأحداث تمتلئ بارتفاعها الجديد فورًا
            };
            // استئناف من النوم: استطلاع فوري + إعادة كتابة النبض
            Microsoft.Win32.SystemEvents.PowerModeChanged += OnPowerModeChanged;
            _heartbeatTimer.Interval = 10000;
            _heartbeatTimer.Tick += delegate { WriteHeartbeat(); };
            _approvalTimer.Interval = 1000;
            _approvalTimer.Tick += delegate { CheckApprovalRequest(); };
            _logTimer.Interval = 5000;
            _logTimer.Tick += delegate { RefreshLogTail(); };
            if (!_demo)
            {
                _heartbeatTimer.Start();
                _approvalTimer.Start();
                _logTimer.Start();
            }
            _pollTimer.Interval = PollIntervalSeconds * 1000;
            _pollTimer.Tick += delegate { PollNow(); };
            if (!_demo && _startupError.Length == 0)
            {
                _pollTimer.Start();
                PollNow();
            }
            if (!_demo) CheckApprovalRequest();
        }


        // ---------- وضع العرض التجريبي (بيانات عينة فقط) ----------
        // لا قراءة إعداد/توكن، لا استطلاع، لا نبض، لا سجل، لا طلب موافقة
        // حقيقي: كل ما هنا نصوص واجهة ثابتة، وأزرار الإرسال/الإرفاق/
        // الموافقة معطلة، وnonce الموافقة يبقى null فلا قرار يُكتب أبدًا.
        private void PopulateDemo()
        {
            string demoLabel = "وضع عرض تجريبي — لا تنفيذ ولا إرسال";
            // تسمية التجريبي في العنوان والترويسة وبطاقة الحالة فقط؛
            // بقية الواجهة تبدو كما الحقيقية تمامًا للحكم البصري
            SetConnectionStatus(3, "وضع عرض تجريبي",
                "بيانات عينة لمعاينة الواجهة فقط، لا اتصال بالمستودع ولا بالنواة.", false);
            _headerCheckLabel.Text = demoLabel;
            _deviceText.Text = "shekomorad09/dan-channel";
            _workdirText.Text = "D:\\DanChannel";
            _lastCheckLabel.Text = "آخر فحص: لم يحدث بعد";
            _deviceNote.Text = "التنفيذ عند النواة فقط؛ النافذة للعرض والإرسال والموافقة.";
            // نبض عينة ظاهر في بطاقة المستخدم كما الحقيقي، بلا أي كتابة ملف
            _heartbeatLabel.Text = "نبض النافذة \u200E22:10\u200E";
            _queueEmpty.Text = "الطابور فارغ — لا قضايا مفتوحة";
            _logList.Items.Clear();
            _logList.Items.Add("22:10\tتم تنفيذ أمر بنجاح");
            _logList.Items.Add("22:08\tرسالة جديدة من دان");
            _logList.Items.Add("22:05\tتم إنشاء نسخة احتياطية");
            _logList.Items.Add("21:58\tطلب موافقة معلّق");
            _logList.Items.Add("21:52\tتم إنشاء نسخة احتياطية");
            _logList.Items.Add("21:47\tرسالة جديدة من دان");
            _logList.Items.Add("21:41\tتم تنفيذ أمر بنجاح");
            _logList.Items.Add("21:36\tرسالة جديدة من شريف");

            if (_demoEmpty)
            {
                // --demo-empty: نفس بطاقة الحالة الفارغة الحقيقية تمامًا،
                // بلا موافقة وبلا رسائل عينة؛ الإرسال/الإرفاق معطلان كالعرض
                ChatItem empty = new ChatItem();
                empty.Kind = ChatItemKind.Empty;
                empty.Header = "قناة دان";
                empty.Body = "لا رسائل بعد. اكتب أول رسالة من الأسفل، أو انتظر أول استطلاع.";
                empty.CopyText = empty.Body;
                List<ChatItem> emptyItems = new List<ChatItem>();
                emptyItems.Add(empty);
                _chat.SetItems(emptyItems);
                _approvalPanel.Visible = false;
                _sendBtn.Enabled = false;
                _attachBtn.Enabled = false;
                _sendBtn.DemoVisualEnabled = true;
                _attachBtn.DemoVisualEnabled = true;
                _input.Enabled = false;
                SetComposerStatus("", false);
                LayoutStaticWrapped();
                return;
            }

            List<ChatItem> items = new List<ChatItem>();
            ChatItem danHello = new ChatItem();
            danHello.Kind = ChatItemKind.Chat;
            danHello.Sender = ChatSender.Dan;
            danHello.Header = "دان · كلام عادي";
            danHello.SubHeader = "#101 · مغلقة · \u200E2026-12-29 22:10\u200E";
            danHello.Body = "مرحبًا شريف، أنا دان. اكتب طلبك وسأعرض النتيجة هنا خطوة بخطوة.";
            danHello.CopyText = danHello.Body;
            danHello.TimeUtc = new DateTime(2026, 12, 29, 20, 10, 0, DateTimeKind.Utc);
            items.Add(danHello);

            // رسالة مجمّعة: نفس المرسل خلال دقيقتين، بلا ترويسة/صورة
            ChatItem danFollow = new ChatItem();
            danFollow.Kind = ChatItemKind.Chat;
            danFollow.Sender = ChatSender.Dan;
            danFollow.Header = "دان · كلام عادي";
            danFollow.SubHeader = "#101 · مغلقة · \u200E2026-12-29 22:12\u200E";
            danFollow.Body = "سأعرض المساحة الحرة أولًا، ثم ما يمكن تنظيفه بأمان.";
            danFollow.CopyText = danFollow.Body;
            danFollow.TimeUtc = new DateTime(2026, 12, 29, 20, 12, 0, DateTimeKind.Utc);
            items.Add(danFollow);

            ChatItem sherifAsk = new ChatItem();
            sherifAsk.Kind = ChatItemKind.Chat;
            sherifAsk.Sender = ChatSender.Sherif;
            sherifAsk.Header = "شريف · كلام عادي";
            sherifAsk.SubHeader = "#102 · مغلقة · \u200E2026-12-29 22:11\u200E";
            sherifAsk.Body = "افحص مساحة القرص وأخبرني بما يمكن تنظيفه بأمان.";
            sherifAsk.CopyText = sherifAsk.Body;
            sherifAsk.TimeUtc = new DateTime(2026, 12, 29, 20, 13, 0, DateTimeKind.Utc);
            items.Add(sherifAsk);

            ChatItem terminal = new ChatItem();
            terminal.Kind = ChatItemKind.Command;
            terminal.Sender = ChatSender.Dan;
            terminal.Header = "دان · أمر تنفيذي";
            terminal.SubHeader = "#103 · مغلقة · \u200E2026-12-29 22:11\u200E";
            terminal.Body = "diskfree {\"path\":\".\"}";
            terminal.BodyIsCode = true;
            terminal.Extra = "C:  48.2 GB free of 119 GB\r\nD:  12.7 GB free of 100 GB";
            terminal.ExtraIsCode = true;
            terminal.Secondary = "النتيجة: اكتمل التنفيذ بنجاح (done)";
            terminal.CopyText = terminal.Body + "\r\n" + terminal.Extra;
            items.Add(terminal);

            ChatItem code = new ChatItem();
            code.Kind = ChatItemKind.Code;
            code.Sender = ChatSender.Dan;
            code.Header = "دان · كود للمراجعة";
            code.SubHeader = "#104 · مغلقة · PowerShell";
            code.Body = "$free = Get-PSDrive C\r\n\"{0:N1} GB\" -f ($free.Free / 1GB)";
            code.BodyIsCode = true;
            code.CopyText = code.Body;
            // فجوة عينة إضافية: في لقطة الأعلى لا تطلّ فقاعة الكود جزئيًا
            // عند حدّ المحادثة فوق بطاقة الموافقة (كانت شريحة 12px)
            code.ExtraGapBefore = 18;
            items.Add(code);

            ChatItem file = new ChatItem();
            file.Kind = ChatItemKind.File;
            file.Sender = ChatSender.Dan;
            file.Header = "دان · مرفق";
            file.SubHeader = "#105 · مغلقة · \u200E2026-12-29 22:12\u200E";
            file.Body = "تقرير-المساحة.txt\r\nالامتداد الحقيقي: .txt · مرفق · 2.4 KB فعليًا (عينة)";
            file.CopyText = file.Body;
            file.FileName = "تقرير-المساحة.txt";
            file.FileBase64 = ""; // عينة: لا محتوى، فلا حفظ ممكن أصلًا
            items.Add(file);

            ChatItem sherifThanks = new ChatItem();
            sherifThanks.Kind = ChatItemKind.Chat;
            sherifThanks.Sender = ChatSender.Sherif;
            sherifThanks.Header = "شريف · كلام عادي";
            sherifThanks.SubHeader = "#106 · مغلقة · \u200E2026-12-29 22:12\u200E";
            sherifThanks.Body = "ممتاز، شكرًا يا دان.";
            sherifThanks.CopyText = sherifThanks.Body;
            items.Add(sherifThanks);

            // حالات عرض إضافية موسومة تجريبية (لا تنفيذ/إرسال أبدًا)
            if (_demoVariant == "longpath")
            {
                _deviceText.Text = "shekomorad09/dan-channel-very-long-repository-name-for-layout-testing";
                _workdirText.Text = "D:\\DanChannel\\archive\\2026\\december\\very-long-folder-name-for-testing\\reports\\disk-space-report-final.txt";
                ChatItem lp = new ChatItem();
                lp.Kind = ChatItemKind.Chat;
                lp.Sender = ChatSender.Dan;
                lp.Header = "دان · كلام عادي";
                lp.SubHeader = "#107 · مغلقة · \u200E2026-12-29 22:13\u200E";
                lp.Body = "التقرير في D:\\DanChannel\\archive\\2026\\december\\very-long-folder-name-for-testing\\reports\\disk-space-report-final.txt جاهز للمراجعة.";
                lp.CopyText = lp.Body;
                items.Add(lp);
            }
            else if (_demoVariant == "mixed")
            {
                ChatItem mx = new ChatItem();
                mx.Kind = ChatItemKind.Chat;
                mx.Sender = ChatSender.Dan;
                mx.Header = "دان · كلام عادي";
                mx.SubHeader = "#107 · مغلقة · \u200E2026-12-29 22:13\u200E";
                mx.Body = "تم فحص القرص C: وجدت 3 ملفات مؤقتة (done)، والتفاصيل في report-2026.txt داخل D:\\DanChannel\\reports.";
                mx.CopyText = mx.Body;
                items.Add(mx);
                ChatItem mx2 = new ChatItem();
                mx2.Kind = ChatItemKind.Chat;
                mx2.Sender = ChatSender.Sherif;
                mx2.Header = "شريف · كلام عادي";
                mx2.SubHeader = "#108 · مغلقة · \u200E2026-12-29 22:14\u200E";
                mx2.Body = "احذف temp\\old-cache فقط، واترك backup-2026.zip كما هو.";
                mx2.CopyText = mx2.Body;
                items.Add(mx2);
            }
            else if (_demoVariant == "code")
            {
                ChatItem cd = new ChatItem();
                cd.Kind = ChatItemKind.Code;
                cd.Sender = ChatSender.Dan;
                cd.Header = "دان · كود للمراجعة";
                cd.SubHeader = "#107 · مغلقة · PowerShell";
                cd.Body = "$items = Get-ChildItem D:\\DanChannel\\temp -Recurse\r\n$items | Measure-Object Length -Sum";
                cd.BodyIsCode = true;
                cd.CopyText = cd.Body;
                items.Add(cd);
            }

            _chat.SetItems(items);
            if (_demoVariant == "code") SetMode("code");
            else if (_demoVariant == "attachment")
            {
                _attachChip.Visible = true;
                _attachLabel.Text = "\u200Eتقرير-المساحة-الكامل-2026.txt\u200E · \u200E2.4 KB\u200E · مرفق تجريبي، لا إرسال";
            }
            else if (_demoVariant == "hover")
            {
                _approveBtn.ForceHover = true;
                _chipCommand.ForceHover = true;
                _chat.SetDemoHover(2);
            }
            else if (_demoVariant == "focus")
            {
                _themeBtn.ForceFocusRing = true;
                _chipChat.ForceFocusRing = true;
            }

            // معاينة بطاقة الموافقة: ظاهرة للتصميم، معطلة القرار كليًا
            _approvalTitle.Text = "طلب موافقة";
            _approvalCountdown.Text = "معاينة تجريبية"; // تسمية صغيرة وحيدة هنا
            _approvalBody.Text =
                "الطالب (مؤلف القضية): شريف\r\n" +
                "هذا الأمر سيحذف ملفات مؤقتة من النظام. هل تريد المتابعة؟";
            _approvalCommand.Text =
                "delete {\"path\":\"temp\\old-cache\",\"recursive\":true}\r\n" +
                "workdir: D:\\DanChannel\r\n" +
                "target: D:\\DanChannel\\temp\\old-cache";
            _rejectBtn.ForceFocusRing = true; // حلقة الرفض الافتراضي مرئية في المعاينة
            _approveBtn.Enabled = false;
            _rejectBtn.Enabled = false;
            // مظهر مفعّل للحكم البصري، بلا أي قرار يُكتب أبدًا
            _approveBtn.DemoVisualEnabled = true;
            _rejectBtn.DemoVisualEnabled = true;
            AcceptButton = null;
            _approvalPanel.Visible = true;

            _sendBtn.Enabled = false;
            _attachBtn.Enabled = false;
            _sendBtn.DemoVisualEnabled = true;   // ألوان مفعّلة للمعاينة
            _attachBtn.DemoVisualEnabled = true; // بلا إرسال/إرفاق فعلي
            _input.Enabled = false; // النص الإرشادي الطبيعي يبقى كما هو
            SetComposerStatus("", false);
            LayoutStaticWrapped();
        }

        private string RepoLabel()
        {
            if (_owner.Length == 0 || _repo.Length == 0) return "غير مضبوط";
            return _owner + "/" + _repo;
        }

        // ---------- الإعداد والتوكن ----------

        private void LoadConfigAndToken()
        {
            try
            {
                string configPath = Path.Combine(_baseDir, "config.json");
                if (!File.Exists(configPath))
                    throw new InvalidOperationException("ملف config.json غير موجود بجوار النافذة. شغّل إعداد النواة أولًا (-Setup) وضع النافذة في نفس المجلد.");
                Dictionary<string, object> config = JsonUtil.AsObject(
                    JsonUtil.Create().DeserializeObject(File.ReadAllText(configPath, Encoding.UTF8)));
                if (config == null) throw new InvalidOperationException("config.json ليس JSON صالحًا.");
                _owner = JsonUtil.GetString(config, "owner").Trim();
                _repo = JsonUtil.GetString(config, "repo").Trim();
                _workdir = JsonUtil.GetString(config, "workdir").Trim();
                if (_owner.Length == 0 || _repo.Length == 0)
                    throw new InvalidOperationException("config.json ناقص: owner أو repo فارغ.");
                // نفس تحقق النواة بالضبط: قيمة شاذة = خطأ بدء ولا أي طلب شبكة
                if (!Regex.IsMatch(_owner, "^[A-Za-z0-9_.-]+$"))
                    throw new InvalidOperationException("config.json: owner غير صالح.");
                if (!Regex.IsMatch(_repo, "^[A-Za-z0-9_.-]+$"))
                    throw new InvalidOperationException("config.json: repo غير صالح.");

                string tokenPath = Path.Combine(_baseDir, "token.dpapi");
                if (!File.Exists(tokenPath))
                    throw new InvalidOperationException("ملف token.dpapi غير موجود بجوار النافذة. يجب أن يكون في نفس مجلد config.json والنواة.");
                // ConvertFrom-SecureString في النواة يكتب HEX لا base64:
                // أزواج hex لبيانات DPAPI، والنص الأصلي UTF-16LE.
                // (فك hex كـ base64 كان ينتج قمامة صامتة ثم "The data is invalid".)
                // فك في الذاكرة فقط، ولا يُسجَّل التوكن أبدًا.
                string encryptedText = File.ReadAllText(tokenPath, Encoding.UTF8).Trim();
                byte[] encrypted = DecodeTokenBytes(encryptedText);
                byte[] plain = ProtectedData.Unprotect(encrypted, null, DataProtectionScope.CurrentUser);
                try
                {
                    _token = Encoding.Unicode.GetString(plain).Trim('\0', ' ', '\r', '\n', '\t');
                }
                finally
                {
                    Array.Clear(plain, 0, plain.Length);
                    Array.Clear(encrypted, 0, encrypted.Length);
                }
                if (string.IsNullOrEmpty(_token))
                    throw new InvalidOperationException("التوكن بعد الفك فارغ. أعد إعداد النواة (-Setup).");
            }
            catch (Exception ex)
            {
                _token = null;
                _startupError = ex.Message;
            }
        }

        // hex (ناتج ConvertFrom-SecureString) أولًا، وbase64 احتياطيًا فقط
        // لملفات قديمة. أي نص آخر يرمي FormatException برسالة واضحة.
        private static byte[] DecodeTokenBytes(string text)
        {
            // فارغ صراحةً: FromBase64String("") يرجع مصفوفة فارغة ثم يرمي
            // Unprotect رسالة غامضة ("The data is invalid") بدل السبب الحقيقي
            if (string.IsNullOrWhiteSpace(text))
                throw new InvalidOperationException("ملف token.dpapi فارغ. أعد إعداد النواة (-Setup) لتوليد التوكن من جديد.");
            bool isHex = text.Length % 2 == 0;
            for (int i = 0; isHex && i < text.Length; i++)
            {
                char c = text[i];
                if (!((c >= '0' && c <= '9') || (c >= 'a' && c <= 'f') || (c >= 'A' && c <= 'F')))
                    isHex = false;
            }
            if (!isHex) return Convert.FromBase64String(text);
            byte[] bytes = new byte[text.Length / 2];
            for (int i = 0; i < bytes.Length; i++)
                bytes[i] = Convert.ToByte(text.Substring(i * 2, 2), 16);
            return bytes;
        }

        // ---------- ألوان التصميم v2 ----------

        // ربط أسماء الواجهة بتوكنات التصميم (المصدر الوحيد للألوان)
        private Color Bg { get { return Tokens.ChatBg; } }
        private Color Side { get { return Tokens.SidebarBg; } }
        private Color PanelColor { get { return Tokens.Surface; } }
        private Color BorderColor { get { return Tokens.Border; } }
        private Color TextColor { get { return Tokens.Text; } }
        private Color MutedColor { get { return Tokens.SecondaryText; } }
        private Color UserColor { get { return Tokens.MyBubble; } }
        private Color InputColor { get { return _dark ? Tokens.Tonal : Tokens.Surface; } }
        private Color CodeBg { get { return Tokens.TerminalBody; } }
        private Color CodeText { get { return Tokens.TerminalText; } }
        private Color Accent { get { return Tokens.Primary; } }

        private void ApplyTheme()
        {
            BackColor = Bg;
            ForeColor = TextColor;
            ApplyThemeRecursive(this);
            if (_themeBtn != null)
            {
                _themeBtn.Text = _dark ? "الوضع الفاتح" : "الوضع الغامق"; // الزر يعرض الهدف
                // الأيقونة تعرض الهدف أيضًا: شمس في الغامق، هلال في الفاتح
                _themeBtn.Icon = _dark ? IconKind.Sun : IconKind.Moon;
                _themeBtn.Invalidate();
            }
            if (_statusDetail != null)
                _statusDetail.ForeColor = _statusDetailIsError ? Tokens.Error : MutedColor;
            if (_composerStatus != null)
                _composerStatus.ForeColor = _composerStatusIsError ? Tokens.Error : MutedColor;
            UpdateChips();
            if (_inputPlaceholder != null)
            {
                _inputPlaceholder.FillColor = InputColor;
                _inputPlaceholder.ForeColor = MutedColor;
                _inputPlaceholder.Invalidate();
            }
            if (_chat != null) _chat.SetTheme(Tokens);
            Invalidate(true); // إعادة رسم كاملة: لا شظايا من السمة/المواضع السابقة
            if (_approvalPanel != null)
                _approvalPanel.Invalidate();
        }

        private void ApplyThemeRecursive(Control parent)
        {
            foreach (Control c in parent.Controls)
            {
                string tag = c.Tag as string;
                if (tag == "side") { c.BackColor = Side; c.ForeColor = TextColor; }
                else if (tag == "bg") { c.BackColor = Bg; c.ForeColor = TextColor; }
                else if (tag == "panel") { c.BackColor = PanelColor; c.ForeColor = TextColor; }
                else if (tag == "user") { c.BackColor = UserColor; c.ForeColor = TextColor; }
                else if (tag == "input") { c.BackColor = InputColor; c.ForeColor = TextColor; }
                else if (tag == "code") { c.BackColor = CodeBg; c.ForeColor = CodeText; }
                else if (tag == "muted") { c.ForeColor = MutedColor; }
                else if (tag == "text") { c.ForeColor = TextColor; }
                else if (tag == "accent") { c.BackColor = Accent; c.ForeColor = Tokens.OnPrimary; }
                else if (tag == "amberText") { c.ForeColor = Tokens.WarningText; }
                else if (tag == "amberTint") { c.BackColor = Tokens.WarningBg; }
                else if (tag == "placeholder") { c.BackColor = InputColor; c.ForeColor = MutedColor; }
                else if (tag == "pillHost") { c.BackColor = Color.Transparent; }
                // ملصقات شفافة فوق البطاقات: لا شريط داكن خلف نص الحالة
                if (c is Label && (tag == "muted" || tag == "text" || tag == "amberText"))
                    c.BackColor = Color.Transparent;
                AvatarControl avatar = c as AvatarControl;
                if (avatar != null)
                {
                    string avatarParentTag = parent == null ? null : parent.Tag as string;
                    avatar.BackColor = tag == "cardAvatar" ? PanelColor
                        : avatarParentTag == "side" ? Side : Bg;
                    avatar.FillColor = Tokens.AvatarStart;
                    avatar.GradientColor = Tokens.AvatarEnd;
                    avatar.LetterColor = Tokens.OnAvatar;
                    avatar.DotColor = Tokens.Success;
                    avatar.Invalidate();
                }
                IconChipControl chip = c as IconChipControl;
                if (chip != null)
                {
                    chip.BackColor = chip.UseAmber ? Tokens.WarningBg : PanelColor;
                    chip.FillColor = chip.UseAmber ? Tokens.WarningBg : Tokens.Tonal;
                    chip.IconColor = chip.UseAmber ? Tokens.WarningText : Tokens.Primary;
                    chip.Invalidate();
                }
                RoundedPanel rounded = c as RoundedPanel;
                if (rounded != null)
                {
                    string parentTag = parent == null ? null : parent.Tag as string;
                    rounded.BackColor = parentTag == "side" ? Side : Bg;
                    rounded.UseShadow = false; // لا ظلال (حكم 4)
                    rounded.ThemeIsDark = _dark;
                    rounded.ShadowColor = Tokens.ShadowColor;
                    if (tag == "user") { rounded.FillColor = UserColor; rounded.BorderColor = BorderColor; }
                    else if (tag == "amberCard") { rounded.FillColor = Tokens.WarningBg; rounded.BorderColor = Tokens.WarningBorder; }
                    else if (tag == "input") { rounded.FillColor = InputColor; rounded.BorderColor = BorderColor; }
                    else { rounded.FillColor = PanelColor; rounded.BorderColor = BorderColor; }
                    rounded.ForeColor = TextColor;
                    rounded.Invalidate();
                }
                DotControl dot = c as DotControl;
                if (dot != null)
                {
                    dot.BackColor = PanelColor;
                    // نسخة محلية: الوصول لعضو على حقل MarshalByRef (CS1690)
                    Color currentDot = dot.DotColor;
                    if (currentDot.IsEmpty) dot.DotColor = Tokens.SecondaryText;
                }
                MaterialButton b = c as MaterialButton;
                if (b != null)
                {
                    string parentTag2 = parent == null ? null : parent.Tag as string;
                    b.BackColor = parentTag2 == "panel" || parentTag2 == "user" ? PanelColor
                        : parentTag2 == "input" || parentTag2 == "pillHost" ? InputColor
                        : parentTag2 == "amberTint" || parentTag2 == "amberCard" ? Tokens.WarningBg
                        : parentTag2 == "side" ? Side : Bg;
                    b.FocusColor = Tokens.Primary;
                    if (tag == "accent" || tag == "approve")
                    {
                        b.FillColor = Tokens.Primary;
                        b.ForeColor = Tokens.OnPrimary;
                        // معطّلًا: OnPrimaryContainer هو توكن Text نفسه
                        // (داكن في الفاتح، شبه أبيض في الغامق) فيبقى
                        // المحتوى 38% مقروءًا على الأزرق الباهت
                        b.DisabledForeColor = Tokens.OnPrimaryContainer;
                        b.BorderColor = Tokens.Primary;
                    }
                    else if (tag == "reject")
                    {
                        b.FillColor = Tokens.Tonal;
                        b.ForeColor = Tokens.Text;
                        // حدود واضحة على الكهرمان في الوضعين (حكم 4)
                        b.BorderColor = Tokens.SecondaryText;
                    }
                    else if (tag != "chip")
                    {
                        b.FillColor = PanelColor;
                        b.ForeColor = MutedColor;
                        b.BorderColor = BorderColor;
                    }
                    b.Invalidate();
                }
                WrappedLabel wrapped = c as WrappedLabel;
                if (wrapped != null)
                {
                    // سطح أقرب سلف موسوم: بطاقة/تحذير/إدخال/خلفية محادثة
                    Color surface = Bg;
                    Control ancestor = c.Parent;
                    while (ancestor != null)
                    {
                        string atag = ancestor.Tag as string;
                        if (atag == "amberCard" || atag == "amberTint") { surface = Tokens.WarningBg; break; }
                        if (atag == "code") { surface = Tokens.TerminalBody; break; }
                        if (atag == "panel") { surface = PanelColor; break; }
                        if (atag == "user") { surface = UserColor; break; }
                        if (atag == "input" || atag == "pillHost") { surface = InputColor; break; }
                        if (atag == "side") { surface = Side; break; }
                        if (atag == "bg") { surface = Bg; break; }
                        ancestor = ancestor.Parent;
                    }
                    wrapped.SurfaceColor = surface;
                    wrapped.Invalidate();
                }
                ApplyThemeRecursive(c);
            }
        }

        // ---------- بناء الواجهة (تخطيط بالحاويات فقط) ----------

        private Label MakeLabel(string text, float size, bool bold, string tag)
        {
            Label l = new Label();
            l.Text = text;
            l.Font = FontCache.Get("Segoe UI", size, bold);
            l.AutoSize = true;
            l.UseMnemonic = false; // & في نص وارد لا يختفي ولا يصير اختصارًا
            // No + MiddleRight = يمين فيزيائي صريح بلا قلب محاذاة RTL؛
            // العربية نفسها تُرسم باتجاهها عبر bidi داخل السطر.
            l.RightToLeft = RightToLeft.No;
            l.TextAlign = ContentAlignment.MiddleRight;
            l.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            l.Tag = tag;
            return l;
        }

        // ملصق ثابت ملفوف: AutoSize=false ومثبت يمينًا/يسارًا في خليته،
        // والارتفاع يُقاس بـ TextRenderer عند العرض الفعلي (LayoutStaticWrapped)
        // حتى لا يتجاوز نص طويل (وسائط موافقة/خطأ/اسم مرفق) عرض النافذة أبدًا.
        private WrappedLabel MakeStaticWrapped(string text, float size, bool bold, string tag, int inset)
        {
            WrappedLabel l = new WrappedLabel();
            l.Text = text;
            l.Font = FontCache.Get("Segoe UI", size, bold);
            l.AutoSize = false;
            l.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
            l.UseMnemonic = false; // وسائط فيها & تُعرض كما هي حرفيًا
            // No + TopRight = يمين فيزيائي صريح؛ والقياس في
            // LayoutStaticWrapped بنفس اتجاه الرسم فلا اختلاف ارتفاع.
            l.TextAlign = ContentAlignment.TopRight;
            l.RightToLeft = RightToLeft.No;
            l.Inset = inset;
            l.Tag = tag;
            l.Size = new Size(60, 20); // عرض حقيقي بعد أول تخطيط
            _staticWrapped.Add(l);
            return l;
        }

        private void LayoutStaticWrapped()
        {
            foreach (WrappedLabel label in _staticWrapped)
            {
                if (label.Parent == null) continue;
                // عرض القياس = عرض الملصق الفعلي دائمًا، لا عرضًا مفترضًا:
                // قياس بعرض ورسم بعرض آخر يقلل الارتفاع ويقص ذيل النص.
                int avail;
                bool plainPanel = label.Parent is Panel &&
                    !(label.Parent is TableLayoutPanel) &&
                    !(label.Parent is FlowLayoutPanel);
                if (plainPanel || label.Parent is FlowLayoutPanel)
                {
                    // مضيف عادي (جسم الموافقة داخل Panel قابل للتمرير) أو
                    // Flow: نحن نملك العرض، فنضبطه صراحة = المتاح ناقص
                    // الحاشية (تشمل مكان شريط التمرير في مضيف الموافقة)،
                    // ونثبّت الموضع أعلى اليسار حتى لا يمدّه Anchor بعرض
                    // آخر بعد القياس. النص نفسه محاذى يمينًا داخل الملصق.
                    avail = label.Parent.ClientSize.Width - label.Inset;
                    if (avail < 80) avail = 80;
                    if (plainPanel)
                    {
                        label.Anchor = AnchorStyles.Top | AnchorStyles.Left;
                        if (label.Left != 0) label.Left = 0;
                        if (label.Top != 0) label.Top = 0;
                    }
                    if (label.Width != avail) label.Width = avail;
                }
                else
                {
                    // خلية TableLayoutPanel: الجدول يملك العرض (Anchor
                    // يسار+يمين يمدّ الملصق لعرض الخلية)، فنقيس بعرض
                    // الملصق الحالي نفسه بعد التخطيط. قبل أول تخطيط
                    // (عرض ابتدائي صغير) نقدّر من الأب، ويُصحَّح عند
                    // OnShown/تغيير الحجم/نبضة العدّ التنازلي.
                    avail = label.Width;
                    if (avail <= 80)
                    {
                        avail = label.Parent.ClientSize.Width - label.Inset;
                        if (avail < 80) avail = 80;
                    }
                }
                int textWidth = avail - label.Padding.Left - label.Padding.Right;
                if (textWidth < 60) textWidth = 60;
                // نفس تقسيم أسطر الرسم وارتفاع سطرها (>=1.5em عربيًا)
                int height = label.MeasureWrappedHeight(textWidth) +
                    label.Padding.Top + label.Padding.Bottom + 2;
                if (label.Height != height) label.Height = height;
                // جسم بطاقة الموافقة داخل مضيف قابل للتمرير: الارتفاع
                // الكامل في AutoScrollMinSize فالذيل قابل للوصول بالتمرير
                // دائمًا، وزرا القرار يبقيان على الشاشة (سقف المضيف 240).
                if (label == _approvalBody && _approvalBodyHost != null)
                {
                    int hostHeight = height;
                    if (hostHeight > 160) hostHeight = 160;
                    if (_approvalBodyHost.Height != hostHeight)
                        _approvalBodyHost.Height = hostHeight;
                    _approvalBodyHost.AutoScrollMinSize = new Size(0, height);
                }
                if (label == _approvalCommand && _approvalCommandHost != null)
                {
                    int cmdHeight = height;
                    if (cmdHeight > 130) cmdHeight = 130;
                    if (_approvalCommandHost.Height != cmdHeight)
                        _approvalCommandHost.Height = cmdHeight;
                    _approvalCommandHost.AutoScrollMinSize = new Size(0, height);
                    bool showCmd = label.Text != null && label.Text.Length > 0;
                    if (_approvalCommandHost.Visible != showCmd)
                        _approvalCommandHost.Visible = showCmd;
                }
            }
        }

        // BeginInvoke آمن عند إغلاق النافذة أثناء استطلاع/إرسال
        private void SafeBeginInvoke(MethodInvoker action)
        {
            if (_closing || IsDisposed || !IsHandleCreated) return;
            try { BeginInvoke(action); }
            catch (ObjectDisposedException ex) { System.Diagnostics.Debug.WriteLine(ex.Message); }
            catch (InvalidOperationException ex) { System.Diagnostics.Debug.WriteLine(ex.Message); }
        }

        private void OnPowerModeChanged(object sender, Microsoft.Win32.PowerModeChangedEventArgs e)
        {
            if (_demo) return; // العرض التجريبي: لا نبض ولا استطلاع عند الاستئناف أبدًا
            if (e.Mode != Microsoft.Win32.PowerModes.Resume) return;
            SafeBeginInvoke(delegate
            {
                WriteHeartbeat();
                _pollBackoffUntilUtc = DateTime.MinValue;
                PollNow();
            });
        }

        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            LayoutStaticWrapped();
            if (_demo) { SyncApprovalHost(); LayoutStaticWrapped(); }
            Refresh(); // إعادة رسم كاملة بعد استقرار التخطيط: لا بقايا حواف من مواضع وسيطة
            if (_chat != null) { _chat.Relayout(); _chat.ScrollToBottom(); }
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            _closing = true;
            Microsoft.Win32.SystemEvents.PowerModeChanged -= OnPowerModeChanged;
            _pollTimer.Stop();
            _heartbeatTimer.Stop();
            _approvalTimer.Stop();
            _logTimer.Stop();
            _approveEnableTimer.Stop();
            _resizeTimer.Stop();
            base.OnFormClosing(e);
        }

        protected override void OnFormClosed(FormClosedEventArgs e)
        {
            _pollTimer.Dispose();
            _heartbeatTimer.Dispose();
            _approvalTimer.Dispose();
            _logTimer.Dispose();
            _approveEnableTimer.Dispose();
            _resizeTimer.Dispose();
            if (_logTip != null) _logTip.Dispose();
            ShadowCache.DisposeAll();
            base.OnFormClosed(e);
        }

        // تنقية عرض: رموز اتجاه ثنائي (bidi) ورموز تحكم تُستبدل بـ _ حتى لا
        // يخدع اسم مثل report<U+202E>gnp.exe العين عن الامتداد الحقيقي.
        private static string SafeDisplayText(string text)
        {
            if (string.IsNullOrEmpty(text)) return "";
            StringBuilder sb = new StringBuilder(text.Length);
            foreach (char ch in text)
            {
                if (ch < 0x20 && ch != '\r' && ch != '\n' && ch != '\t') sb.Append('_');
                else if (ch == '\u200e' || ch == '\u200f' ||
                    (ch >= '\u202a' && ch <= '\u202e') ||
                    (ch >= '\u2066' && ch <= '\u2069') || ch == '\ufeff') sb.Append('_');
                else sb.Append(ch);
            }
            return sb.ToString();
        }

        // سطر واحد: تجريد كل رموز التحكم <0x20 بلا استثناء (لا أسطر ولا
        // تبويب) + رموز bidi. للأسماء والمؤلفين والعناوين القصيرة.
        private static string SafeDisplaySingleLine(string text)
        {
            if (string.IsNullOrEmpty(text)) return "";
            StringBuilder sb = new StringBuilder(text.Length);
            foreach (char ch in text)
            {
                if (ch < 0x20 || ch == 0x7f) sb.Append('_');
                else if (ch == '\u200e' || ch == '\u200f' ||
                    (ch >= '\u202a' && ch <= '\u202e') ||
                    (ch >= '\u2066' && ch <= '\u2069') || ch == '\ufeff') sb.Append('_');
                else sb.Append(ch);
            }
            return sb.ToString();
        }

        private static string SafeDisplayFileName(string name)
        {
            string only = Path.GetFileName(name == null ? "" : name);
            string safe = SafeDisplaySingleLine(only);
            return safe.Length == 0 ? "(بلا اسم)" : safe;
        }

        private MaterialButton MakeButton(string text, string tag)
        {
            MaterialButton b = new MaterialButton();
            b.RightToLeft = RightToLeft.Yes; // أيقونة يمين النص وإرسال معكوس لليسار
            b.Text = text;
            b.Tag = tag;
            b.AutoSize = true;
            b.Padding = new Padding(12, 8, 12, 8);
            b.Font = FontCache.Get("Segoe UI", 10.5f, false);
            b.Radius = tag == "chip" ? 999 : 6; // رقائق حبة، صغير 6
            return b;
        }

        private void BuildUi()
        {
            _split = new PlainSplit();
            _split.RightToLeft = RightToLeft.No; // Panel1 يسارًا (محادثة) وPanel2 يمينًا (شريط جانبي) فيزيائيًا
            _split.Panel1.RightToLeft = RightToLeft.No;
            _split.Panel2.RightToLeft = RightToLeft.No;
            _split.Size = new Size(1150, 700);
            _split.Dock = DockStyle.Fill;
            _split.Orientation = Orientation.Vertical;
            // تخطيط RTL يدوي: المحادثة يسارًا (Panel1) والشريط الجانبي
            // يمينًا فيزيائيًا (Panel2 ثابت العرض)
            _split.FixedPanel = FixedPanel.Panel2;
            _split.Panel1MinSize = 520;
            _split.Panel2MinSize = Ui.S(300);
            // طرح عرض الفاصل نفسه حتى يكون الشريط الجانبي 300 فعلًا
            _split.SplitterDistance = 1150 - Ui.S(300) - _split.SplitterWidth;
            _split.Tag = "bg";
            // لوحتا الفاصل تُنشآن داخليًا بـ DoubleBuffered افتراضي
            // (WS_EX_COMPOSITED) فيرسم ويندوز حافة رمادية أعلى/يسار
            // أبنائهما؛ الخاصية محمية فتُطفأ بالانعكاس صراحة
            DisableDoubleBuffering(_split.Panel1);
            DisableDoubleBuffering(_split.Panel2);
            Controls.Add(_split);

            BuildMainArea(_split.Panel1);
            BuildSidebar(_split.Panel2);
        }

        private static void DisableDoubleBuffering(Control control)
        {
            PropertyInfo prop = typeof(Control).GetProperty("DoubleBuffered",
                BindingFlags.Instance | BindingFlags.NonPublic);
            if (prop != null) prop.SetValue(control, false, null);
        }

        private RoundedPanel MakeSidebarCard(int rows)
        {
            RoundedPanel card = new RoundedPanel();
            card.RightToLeft = RightToLeft.No;
            card.ColumnCount = 1;
            card.RowCount = rows;
            card.Dock = DockStyle.Fill;
            card.AutoSize = false;
            card.Radius = 12;
            // بلا ظل: شريحة الظل الأفقية كانت ترسم خطًا حادًا فوق كل
            // بطاقة؛ حدود التوكن الناعمة تكفي في الوضعين
            card.Shadow = false;
            card.SuppressLightBorder = false; // حدود توكن ناعمة مقصودة تحدد البطاقة، لا خط فاصل حاد
            card.Padding = new Padding(12, 6, 12, 6); // عمودي 6: يوفر 4px لكل بطاقة لميزانية الحالة/الجهاز
            card.Margin = new Padding(0, 6, 0, 0); // فجوة 6: توفر ارتفاعًا للهوية/المستخدم/الأحداث
            card.Tag = "panel";
            card.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
            return card;
        }

        private TableLayoutPanel MakeCardHeading(string text, IconKind icon)
        {
            TableLayoutPanel head = new PlainTable { CellBorderStyle = TableLayoutPanelCellBorderStyle.None, BorderStyle = BorderStyle.None };
            head.RightToLeft = RightToLeft.No; // عنوان يمينًا وشريحة أيقونة أقصى اليمين
            head.ColumnCount = 2;
            head.RowCount = 1;
            head.AutoSize = true;
            head.Dock = DockStyle.Fill;
            head.Margin = new Padding(0, 0, 0, 4);
            head.Tag = null;
            head.BackColor = Color.Transparent;
            head.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
            head.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            Label label = MakeLabel(text, 11f, true, "text");
            label.Font = FontCache.GetSemibold(11f); // عنوان بطاقة: تباين واضح عن الجسم 9.5 والثانوي 8.5
            label.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            label.Margin = new Padding(0, 4, 0, 0);
            IconChipControl chip = new IconChipControl();
            chip.Icon = icon;
            head.Controls.Add(label, 0, 0);
            head.Controls.Add(chip, 1, 0);
            return head;
        }

        // صف جهاز: عمود قيمة LTR (يسارًا فيزيائيًا، ملفوفة عند الطول) +
        // عمود تسمية عربية (يمينًا) في السطر نفسه
        private TableLayoutPanel MakeDeviceRow(string labelText, WrappedLabel value, int topMargin)
        {
            TableLayoutPanel row = new PlainTable { CellBorderStyle = TableLayoutPanelCellBorderStyle.None, BorderStyle = BorderStyle.None };
            row.RightToLeft = RightToLeft.No;
            row.ColumnCount = 2;
            row.RowCount = 1;
            row.AutoSize = true;
            row.Dock = DockStyle.Fill;
            row.Margin = new Padding(0, topMargin, 0, 0);
            row.Tag = null;
            row.BackColor = Color.Transparent;
            row.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
            row.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            value.LtrValue = true;
            value.EllipsisSingleLine = true; // مسار طويل: نقاط حذف لا قصّ/فيض
            value.Font = FontCache.Get("Segoe UI", 9f, false);
            value.TextAlign = ContentAlignment.TopLeft;
            value.Dock = DockStyle.Fill;
            value.MinimumSize = new Size(0, 0);
            value.Margin = new Padding(0);
            Label label = MakeLabel(labelText, 9.5f, false, "muted");
            label.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            label.Margin = new Padding(8, 1, 0, 0);
            row.Controls.Add(value, 0, 0);
            row.Controls.Add(label, 1, 0);
            return row;
        }

        private void BuildSidebar(Control host)
        {
            // شريط جانبي 300، حاشية 12، بطاقات: هوية/حالة/جهاز/طابور/
            // أحداث (آخر 4-6 بلا تمرير جانبي)/مستخدم. الارتفاعات تقريبية
            // تتكيف مع المحتوى الحقيقي فقط (لا بيانات جهاز مخترعة).
            TableLayoutPanel table = new PlainTable { CellBorderStyle = TableLayoutPanelCellBorderStyle.None, BorderStyle = BorderStyle.None };
            _sidebarTable = table;
            table.RightToLeft = RightToLeft.No;
            table.Dock = DockStyle.Fill;
            table.ColumnCount = 1;
            table.RowCount = 6;
            table.Padding = new Padding(10);
            table.Tag = "side";
            // ميزانية ارتفاع صريحة عند 96dpi (الصف يشمل هامش البطاقة
            // العلوي 8 عدا الهوية 0، وحشوة البطاقة العمودية 6+6):
            // حشوة جدول 20 + هوية 50 + حالة 118 + جهاز 214 + طابور
            // 86 + مستخدم 56 = ثابت 544، والأحداث تأخذ الباقي وحدها:
            // 137 عند عميل 681 (الحد الأدنى) و153 عند 697 مكبّرًا.
            // داخل البطاقات: هوية 38 (صورة 36)، حالة 98 (عنوان ~20 +
            // هامش 2 + تفصيل خطأ 4 أسطر ~74؛ نجاح 3 أسطر وخطأ بدء
            // ~3 أسطر أقصر)، جهاز 194 (عنوان 32 + تسميتا مستودع/
            // مجلد وقيمتاهما وآخر فحص وملاحظة سطرين؛ مجلد ملفوف
            // سطرين داخلها بعد توفير هوامش 8)، طابور 66 (عنوان 32 +
            // قائمة 34)، أحداث قائمة 85 عند الحد الأدنى (137 - هامش
            // 8 - حشوة 12 - عنوان 32 = 4 أسطر × 21 + 1)، مستخدم 36
            // (صورة 36) — فتظهر البطاقات الست كلها بلا قصّ
            table.RowStyles.Add(new RowStyle(SizeType.Absolute, 60f));  // هوية: عنوان+فرعي بلا قصّ
            table.RowStyles.Add(new RowStyle(SizeType.Absolute, 100f)); // حالة
            table.RowStyles.Add(new RowStyle(SizeType.Absolute, 158f)); // جهاز (صفوف مدمجة)
            table.RowStyles.Add(new RowStyle(SizeType.Absolute, 78f));  // طابور
            table.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));  // أحداث
            table.RowStyles.Add(new RowStyle(SizeType.Absolute, 62f));  // مستخدم: اسم+نبض بلا قصّ علوي
            host.Controls.Add(table);

            // بطاقة الهوية: صورة رمزية 36 يمينًا ونصوص بجانبها
            RoundedPanel identityCard = MakeSidebarCard(1);
            identityCard.Margin = new Padding(0);
            identityCard.Padding = new Padding(12, 4, 12, 4); // عنوان+فرعي بلا قصّ أسفل البطاقة
            TableLayoutPanel titleTable = new PlainTable { CellBorderStyle = TableLayoutPanelCellBorderStyle.None, BorderStyle = BorderStyle.None };
            titleTable.RightToLeft = RightToLeft.No;
            titleTable.ColumnCount = 2;
            titleTable.RowCount = 1;
            titleTable.AutoSize = true;
            titleTable.Margin = new Padding(0);
            titleTable.Dock = DockStyle.Fill;
            titleTable.Tag = null;
            titleTable.BackColor = Color.Transparent;
            titleTable.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
            titleTable.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            FlowLayoutPanel titleFlow = new PlainFlow();
            titleFlow.RightToLeft = RightToLeft.No;
            titleFlow.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            titleFlow.FlowDirection = FlowDirection.TopDown;
            titleFlow.WrapContents = false;
            titleFlow.AutoSize = true;
            titleFlow.Margin = new Padding(0);
            titleFlow.Tag = null;
            titleFlow.BackColor = Color.Transparent;
            // ارتفاعات صريحة للعربية: الافتراضي (25/15) كان يقصّ
            // نقاط العنوان وذيول الفرعي عند حدّي الملصق والبطاقة
            Label identityTitle = MakeLabel("قناة دان", 13f, true, "text");
            identityTitle.Margin = new Padding(0);
            identityTitle.MinimumSize = new Size(0, 30);
            Label identitySub = MakeLabel("النافذة \u200Ev1.2\u200E · \u200EDan Channel\u200E", 8.5f, false, "muted");
            identitySub.Margin = new Padding(0, 2, 0, 0);
            identitySub.MinimumSize = new Size(0, 19);
            titleFlow.Controls.Add(identityTitle);
            titleFlow.Controls.Add(identitySub);
            AvatarControl sideAvatar = new AvatarControl();
            sideAvatar.Size = new Size(Ui.S(36), Ui.S(36));
            sideAvatar.Margin = new Padding(8, 0, 0, 0);
            sideAvatar.Tag = "cardAvatar";
            titleTable.Controls.Add(titleFlow, 0, 0);
            titleTable.Controls.Add(sideAvatar, 1, 0);
            identityCard.Controls.Add(titleTable, 0, 0);
            table.Controls.Add(identityCard, 0, 0);

            RoundedPanel statusCard = MakeSidebarCard(2);
            // جدول لا Flow: عنوان الحالة يأخذ العرض الباقي كاملًا
            // فلا يُقصّ («جارٍ الاتصال بالمستودع» كان مقصوصًا)
            TableLayoutPanel statusRow = new PlainTable { CellBorderStyle = TableLayoutPanelCellBorderStyle.None, BorderStyle = BorderStyle.None };
            statusRow.RightToLeft = RightToLeft.No;
            statusRow.ColumnCount = 2;
            statusRow.RowCount = 1;
            statusRow.AutoSize = true;
            statusRow.Dock = DockStyle.Fill;
            statusRow.Tag = null;
            statusRow.BackColor = Color.Transparent;
            statusRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
            statusRow.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            _statusDot = new DotControl();
            _statusDot.AccessibleName = "حالة الاتصال";
            _statusDot.AccessibleRole = AccessibleRole.StaticText;
            _statusDot.DotColor = Tokens.WarningText;
            _statusDot.Anchor = AnchorStyles.None;
            _statusDot.Margin = new Padding(8, 0, 0, 0);
            _statusText = MakeLabel("جارٍ الاتصال بالمستودع...", 11f, true, "text");
            _statusText.Font = FontCache.GetSemibold(11f);
            _statusText.AutoSize = false;
            _statusText.Dock = DockStyle.Fill;
            _statusText.TextAlign = ContentAlignment.MiddleRight;
            _statusText.Margin = new Padding(0);
            statusRow.Controls.Add(_statusText, 0, 0);
            statusRow.Controls.Add(_statusDot, 1, 0);
            statusCard.Controls.Add(statusRow, 0, 0);
            _statusDetail = MakeStaticWrapped("", 8.5f, false, "muted", 24);
            _statusDetail.Margin = new Padding(0, 2, 0, 0); // هامش 2: تفصيل خطأ 4 أسطر داخل 98
            statusCard.Controls.Add(_statusDetail, 0, 1);
            table.Controls.Add(statusCard, 0, 1);

            // بطاقة الجهاز: مستودع/مجلد عمل/آخر فحص فقط، لا مواصفات مخترعة
            // تسمية صغيرة هادئة فوق كل قيمة، والقيمة اللاتينية معزولة
            // الاتجاه ومحاذاة يمينًا نظيفة بلا خلط bidi مع التسمية
            // صفوف مدمجة: التسمية والقيمة في سطر واحد لكل حقل، فلا
            // نصف بطاقة فارغ أسفل المحتوى
            RoundedPanel deviceCard = MakeSidebarCard(5);
            deviceCard.Controls.Add(MakeCardHeading("حالة الجهاز", IconKind.Monitor), 0, 0);
            // صف لكل حقل: تسمية عربية يمينًا وقيمة LTR معزولة يسارًا في
            // السطر نفسه، فترتيب القراءة واضح بلا خلط bidi
            _deviceText = MakeStaticWrapped("", 9.5f, false, "text", 24);
            deviceCard.Controls.Add(MakeDeviceRow("المستودع:\u200F", _deviceText, 4), 0, 1);
            _workdirText = MakeStaticWrapped("", 9.5f, false, "text", 24);
            deviceCard.Controls.Add(MakeDeviceRow("مجلد العمل:\u200F", _workdirText, 3), 0, 2);
            _lastCheckLabel = MakeLabel("آخر فحص: لم يحدث بعد", 8.5f, false, "muted");
            _lastCheckLabel.Margin = new Padding(0, 3, 0, 0);
            deviceCard.Controls.Add(_lastCheckLabel, 0, 3);
            _deviceNote = MakeStaticWrapped("", 8.5f, false, "muted", 24);
            _deviceNote.Margin = new Padding(0, 2, 0, 0); // سطراها داخل البطاقة لا عند حدها
            deviceCard.Controls.Add(_deviceNote, 0, 4);
            table.Controls.Add(deviceCard, 0, 2);

            RoundedPanel queueCard = MakeSidebarCard(2);
            queueCard.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            queueCard.RowStyles.Add(new RowStyle(SizeType.Absolute, 28f)); // داخل البطاقة بلا فيض سفلي
            queueCard.Controls.Add(MakeCardHeading("الطابور (قضايا مفتوحة)", IconKind.List), 0, 0);
            _queueList = new ListBox();
            _queueList.AccessibleName = "الطابور";
            _queueList.RightToLeft = RightToLeft.Yes; // عناصر عربية محاذاة يمينًا
            _queueList.Dock = DockStyle.Fill;
            _queueList.Tag = "panel";
            _queueList.Font = FontCache.Get("Segoe UI", 9f, false);
            _queueList.BorderStyle = BorderStyle.None;
            _queueList.IntegralHeight = false;
            _queueList.Visible = false;
            queueCard.Controls.Add(_queueList, 0, 1);
            _queueEmpty = MakeLabel("الطابور فارغ — لا قضايا مفتوحة", 8.5f, false, "muted");
            _queueEmpty.AutoSize = false;
            _queueEmpty.Dock = DockStyle.Fill;
            _queueEmpty.TextAlign = ContentAlignment.MiddleCenter;
            queueCard.Controls.Add(_queueEmpty, 0, 1);
            _queueEmpty.BringToFront();
            table.Controls.Add(queueCard, 0, 3);

            RoundedPanel logCard = MakeSidebarCard(2);
            logCard.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            logCard.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));
            logCard.Controls.Add(MakeCardHeading("آخر الأحداث (سجل النواة)", IconKind.Clock), 0, 0);
            _logList = new ListBox();
            _logList.AccessibleName = "آخر الأحداث";
            _logList.Dock = DockStyle.Fill;
            _logList.Tag = "panel";
            _logList.Font = FontCache.Get("Segoe UI", 8.5f, false);
            _logList.BorderStyle = BorderStyle.None;
            _logList.IntegralHeight = false;
            // رسم يدوي RTL: وقت معزول LTR يمينًا ورسالة تُقصّ بنقاط
            // حذف عند طرفها الأيسر، بحشوة جانبية فلا قصّ من أي جهة.
            // ارتفاع السطر 20 عند 8.5pt، والنص موسّط عموديًا فيه.
            _logList.RightToLeft = RightToLeft.No;
            _logList.DrawMode = DrawMode.OwnerDrawFixed;
            _logList.ItemHeight = Ui.S(20); // 8 أحداث تملأ البطاقة مكبّرًا بلا تمرير
            _logList.DrawItem += DrawLogItem;
            _logList.MouseMove += OnLogMouseMove;
            _logTip = new ToolTip();
            logCard.Controls.Add(_logList, 0, 1);
            table.Controls.Add(logCard, 0, 4);

            // بطاقة المستخدم: شريف + نبض النافذة تحت الاسم
            RoundedPanel userCard = MakeSidebarCard(1);
            userCard.Padding = new Padding(12, 4, 12, 4); // اسم+نبض بلا قصّ علوي/سفلي
            TableLayoutPanel userTable = new PlainTable { CellBorderStyle = TableLayoutPanelCellBorderStyle.None, BorderStyle = BorderStyle.None };
            userTable.RightToLeft = RightToLeft.No;
            userTable.ColumnCount = 2;
            userTable.RowCount = 2;
            userTable.AutoSize = true;
            userTable.Margin = new Padding(0);
            userTable.Dock = DockStyle.Fill;
            userTable.Tag = null;
            userTable.BackColor = Color.Transparent;
            userTable.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
            userTable.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            Label userLabel = MakeLabel("شريف", 11f, true, "text");
            userLabel.Font = FontCache.GetSemibold(11f);
            userLabel.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            userLabel.Margin = new Padding(0);
            userLabel.MinimumSize = new Size(0, 26); // نقاط «شريف» كانت مقصوصة أعلى ملصق 20
            _heartbeatLabel = MakeLabel("", 8.5f, false, "muted");
            _heartbeatLabel.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            _heartbeatLabel.Margin = new Padding(0, 2, 0, 0);
            _heartbeatLabel.MinimumSize = new Size(0, 19);
            AvatarControl userAvatar = new AvatarControl();
            userAvatar.Letter = "ش";
            userAvatar.Size = new Size(Ui.S(36), Ui.S(36));
            userAvatar.Margin = new Padding(8, 0, 0, 0);
            userAvatar.Anchor = AnchorStyles.None;
            userAvatar.Tag = "cardAvatar";
            userTable.Controls.Add(userLabel, 0, 0);
            userTable.Controls.Add(_heartbeatLabel, 0, 1);
            userTable.Controls.Add(userAvatar, 1, 0);
            userTable.SetRowSpan(userAvatar, 2);
            userCard.Controls.Add(userTable, 0, 0);
            table.Controls.Add(userCard, 0, 5);
        }

        private void BuildMainArea(Control host)
        {
            TableLayoutPanel table = new PlainTable { CellBorderStyle = TableLayoutPanelCellBorderStyle.None, BorderStyle = BorderStyle.None };
            table.RightToLeft = RightToLeft.No;
            table.Dock = DockStyle.Fill;
            table.ColumnCount = 1;
            table.RowCount = 4;
            table.Tag = "bg";
            table.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            table.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));
            table.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            table.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            host.Controls.Add(table);

            // الترويسة
            TableLayoutPanel header = new PlainTable { CellBorderStyle = TableLayoutPanelCellBorderStyle.None, BorderStyle = BorderStyle.None };
            header.RightToLeft = RightToLeft.No; // عمود 0 يسارًا (سمة) وعمود 1 يمينًا (عنوان)
            header.ColumnCount = 3;
            header.AutoSize = true;
            header.Dock = DockStyle.Fill;
            header.Padding = new Padding(16, 6, 16, 6); // ترويسة أدمج: ارتفاع أكثر للمحادثة
            header.Tag = "bg";
            // RTL يدوي: صورة رمزية وعنوان يمينًا وزر السمة يسارًا فيزيائيًا
            header.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            header.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
            header.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            FlowLayoutPanel headerFlow = new PlainFlow();
            headerFlow.RightToLeft = RightToLeft.No;
            headerFlow.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            headerFlow.FlowDirection = FlowDirection.TopDown;
            headerFlow.WrapContents = false;
            headerFlow.AutoSize = true;
            headerFlow.Tag = "bg";
            headerFlow.Controls.Add(MakeLabel("المحادثة مع دان", 13f, true, "text"));
            _headerCheckLabel = MakeLabel("آخر فحص: لم يحدث بعد", 8.5f, false, "muted");
            headerFlow.Controls.Add(_headerCheckLabel);
            header.Controls.Add(headerFlow, 1, 0);
            AvatarControl headerAvatar = new AvatarControl();
            headerAvatar.Size = new Size(Ui.S(36), Ui.S(36));
            headerAvatar.Margin = new Padding(8, 0, 0, 0);
            header.Controls.Add(headerAvatar, 2, 0);
            _themeBtn = MakeButton("الوضع الغامق", "chip");
            _themeBtn.Icon = IconKind.Moon; // الافتراضي فاتح؛ ApplyTheme يزامنها
            _themeBtn.Radius = 999;
            _themeBtn.Font = FontCache.Get("Segoe UI", 9f, false);
            _themeBtn.Padding = new Padding(12, 4, 12, 4);
            _themeBtn.Anchor = AnchorStyles.None; // موسّط عموديًا مع الصورة الرمزية
            _themeBtn.Click += delegate
            {
                _dark = !_dark;
                ApplyTheme(); // يعيد رسم المحادثة الافتراضية بالفرش الجديدة
            };
            header.Controls.Add(_themeBtn, 0, 0);
            table.Controls.Add(header, 0, 0);

            // المحادثة: عنصر افتراضي واحد + شريط تمرير، رسم المرئي فقط
            _chat = new VirtualChatControl();
            _chat.Dock = DockStyle.Fill;
            _chat.Tag = "bg";
            _chat.CopyHandler = delegate(string text)
            {
                if (_demo) { SetComposerStatus("", false); return; } // عينة: لا نسخ ولا حالة
                try
                {
                    Clipboard.SetText(text == null ? "" : text);
                    SetComposerStatus("اتنسخ.", false);
                }
                catch (Exception ex)
                {
                    SetComposerStatus("تعذر النسخ: " + ex.Message, true);
                }
            };
            _chat.SaveFileHandler = delegate(string name, string base64)
            {
                if (_demo) { SetComposerStatus("", false); return; } // عينة بلا محتوى: لا خطأ أحمر
                SaveAttachmentCopy(name, base64);
            };
            _chat.Resize += delegate { _resizeTimer.Stop(); _resizeTimer.Start(); };
            table.Controls.Add(_chat, 0, 1);

            BuildApprovalPanel();
            table.Controls.Add(_approvalHost, 0, 2);

            Control composer = BuildComposer();
            table.Controls.Add(composer, 0, 3);
        }

        // موضع بطاقة الموافقة صريح لا معتمد على Anchor وحده: عرض
        // min(500, max(320, عرض المضيف-32)) محاذاة يمينًا بهامش 16
        // وأعلى 8، ويُعاد عند كل تغيير عرض للمضيف. حارس إعادة الدخول
        // لأن ضبط العرض/الخط يطلق Resize متزامنًا داخل المزامنة نفسها.
        private void SyncApprovalHost()
        {
            if (_approvalHost == null || _approvalPanel == null) return;
            if (_syncingApprovalHost) return;
            _syncingApprovalHost = true;
            try
            {
                int hostWidth = _approvalHost.ClientSize.Width;
                if (hostWidth > 0)
                {
                    int width = Math.Min(Ui.S(500), Math.Max(320, hostWidth - 32));
                    // تثبيت العرض المطلوب بحدين متساويين (AutoSize للارتفاع
                    // فقط عمليًا) بدل حد ثابت 500 يفيض عن مضيف أضيق
                    // ترتيب آمن: لا حد أدنى أكبر من الأقصى لحظيًا أبدًا
                    if (_approvalPanel.MaximumSize.Width < width)
                        _approvalPanel.MaximumSize = new Size(width, 0);
                    if (_approvalPanel.MinimumSize.Width != width)
                        _approvalPanel.MinimumSize = new Size(width, 0);
                    if (_approvalPanel.MaximumSize.Width != width)
                        _approvalPanel.MaximumSize = new Size(width, 0);
                    if (_approvalPanel.Width != width) _approvalPanel.Width = width;
                    int left = hostWidth - width - 16;
                    if (left < 0) left = 0; // مضيف أضيق من 336: لا خروج يسارًا
                    if (_approvalPanel.Left != left) _approvalPanel.Left = left;
                    if (_approvalPanel.Top != 4) _approvalPanel.Top = 4;
                    AdaptApprovalButtons(width);
                    _approvalPanel.PerformLayout();
                }
                int height = _approvalPanel.Visible
                    ? _approvalPanel.Height + _approvalPanel.Margin.Top + _approvalPanel.Margin.Bottom
                    : 0;
                if (_approvalHost.Height != height) _approvalHost.Height = height;
            }
            finally { _syncingApprovalHost = false; }
        }

        // عند عرض 320 ينقسم صف الزرين 50/50 فيبقى لكل زر ~140px:
        // خط أصغر وحشوة أضيق حتى لا يُقص نص الموافقة/الرفض مع الأيقونة
        private void AdaptApprovalButtons(int panelWidth)
        {
            if (_approveBtn == null || _rejectBtn == null) return;
            bool narrow = panelWidth < Ui.S(420);
            float size = narrow ? 9f : 10.5f;
            Padding pad = narrow ? new Padding(4, 5, 4, 5) : new Padding(12, 5, 12, 5); // أدمج: المحادثة فوق البطاقة تكفي فقاعة الطرفية كاملة
            if (_approveBtn.Font.Size != size)
                _approveBtn.Font = FontCache.Get("Segoe UI", size, true);
            if (_rejectBtn.Font.Size != size)
                _rejectBtn.Font = FontCache.Get("Segoe UI", size, true);
            if (_approveBtn.Padding != pad) _approveBtn.Padding = pad;
            if (_rejectBtn.Padding != pad) _rejectBtn.Padding = pad;
        }

        private void BuildApprovalPanel()
        {
            // بطاقة موافقة حتى 500 (وأضيق مع المضيف) محاذاة يمينًا داخل
            // مضيف يزامن موضعها وارتفاعه؛ منطق القرار/التركيز/المهلة كما هو
            _approvalHost = new PlainPanel();
            _approvalHost.RightToLeft = RightToLeft.No;
            _approvalHost.Dock = DockStyle.Fill;
            _approvalHost.Height = 0;
            _approvalHost.Margin = new Padding(0);
            _approvalHost.Tag = "bg";
            _approvalPanel = new RoundedPanel();
            _approvalPanel.RightToLeft = RightToLeft.No;
            _approvalPanel.Dock = DockStyle.None;
            _approvalPanel.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            _approvalPanel.AutoSize = true;
            _approvalPanel.AutoSizeMode = AutoSizeMode.GrowAndShrink; // ارتفاع المحتوى فقط
            // حدان مبدئيان مرنان؛ SyncApprovalHost يثبتهما على العرض
            // المحسوب من عرض المضيف الحالي عند كل تغيير
            _approvalPanel.MinimumSize = new Size(320, 0);
            _approvalPanel.MaximumSize = new Size(Ui.S(500), 0);
            _approvalPanel.Width = Ui.S(500);
            _approvalPanel.Padding = new Padding(2, 2, 2, 4);
            _approvalPanel.Margin = new Padding(16, 4, 16, 4); // المضيف يحجز مكانها في التخطيط لا تراكب
            _approvalPanel.Radius = 12;
            _approvalPanel.Shadow = false; // حدود التحذير تكفي، بلا إزاحة ظل فارغة
            _approvalPanel.BorderWidth = 1f; // حدود 1px (حكم 4)
            _approvalPanel.ForceBorder = true;
            _approvalPanel.Tag = "amberCard";
            _approvalPanel.Visible = false;
            _approvalPanel.Resize += delegate { SyncApprovalHost(); };
            _approvalPanel.VisibleChanged += delegate { SyncApprovalHost(); };
            _approvalHost.Resize += delegate { SyncApprovalHost(); };
            _approvalHost.Controls.Add(_approvalPanel);

            TableLayoutPanel t = new PlainTable { CellBorderStyle = TableLayoutPanelCellBorderStyle.None, BorderStyle = BorderStyle.None };
            t.RightToLeft = RightToLeft.No;
            t.ColumnCount = 1;
            t.RowCount = 4; // عنوان/شرح/أمر دقيق LTR/أزرار
            t.AutoSize = true;
            t.AutoSizeMode = AutoSizeMode.GrowAndShrink;
            t.Dock = DockStyle.Fill;
            t.Padding = new Padding(12, 6, 12, 6);
            // صفوف AutoSize صريحة: بلا أنماط كانت الصفوف تتقاسم أي
            // ارتفاع زائد فيبقى كهرمان فارغ أسفل الزرين
            t.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            t.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            t.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            t.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            t.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
            t.Tag = null;
            t.BackColor = Color.Transparent;
            _approvalPanel.Controls.Add(t, 0, 0);

            TableLayoutPanel head = new PlainTable { CellBorderStyle = TableLayoutPanelCellBorderStyle.None, BorderStyle = BorderStyle.None };
            head.RightToLeft = RightToLeft.No; // عدّ يسارًا وعنوان يمينًا
            head.ColumnCount = 3;
            head.RowCount = 1;
            head.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            head.AutoSize = true;
            head.Dock = DockStyle.Fill;
            head.Tag = null;
            head.BackColor = Color.Transparent;
            // RTL يدوي: درع وعنوان يمينًا والعدّ يسارًا
            head.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            head.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
            head.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            _approvalTitle = MakeLabel("طلب موافقة", 11f, true, "amberText");
            _approvalTitle.Font = FontCache.GetSemibold(11f);
            _approvalTitle.Dock = DockStyle.Fill;
            _approvalTitle.TextAlign = ContentAlignment.MiddleRight;
            _approvalCountdown = MakeLabel("بانتظار قرارك", 8.5f, false, "muted");
            IconChipControl shield = new IconChipControl();
            shield.Icon = IconKind.Warning; // E7BA مع بديل متجهي
            shield.UseAmber = true;
            head.Controls.Add(_approvalCountdown, 0, 0);
            head.Controls.Add(_approvalTitle, 1, 0);
            head.Controls.Add(shield, 2, 0);
            t.Controls.Add(head, 0, 0);

            _approvalBodyHost = new PlainPanel();
            _approvalBodyHost.RightToLeft = RightToLeft.No;
            _approvalBodyHost.AutoScroll = true;
            _approvalBodyHost.Dock = DockStyle.Fill;
            _approvalBodyHost.Height = 40;
            _approvalBodyHost.MaximumSize = new Size(0, 240); // سقف التمرير
            _approvalBodyHost.Margin = new Padding(0, 4, 0, 6);
            _approvalBodyHost.Tag = "amberTint"; // نفس صبغة البطاقة الكهرمانية
            _approvalBody = MakeStaticWrapped("", 10.5f, false, "text", 24);
            _approvalBody.Margin = new Padding(0);
            _approvalBodyHost.Controls.Add(_approvalBody);
            // أي تغيير عرض للمضيف يعيد قياس الجسم بنفس العرض الجديد
            _approvalBodyHost.Resize += delegate { LayoutStaticWrapped(); };
            t.Controls.Add(_approvalBodyHost, 0, 1);

            // الأمر الدقيق ومسارات الهدف في كتلة LTR مستقلة (حكم 4):
            // لا خلط bidi بين الشرح العربي والأمر/المسارات أبدًا
            _approvalCommandHost = new PlainPanel();
            _approvalCommandHost.RightToLeft = RightToLeft.No;
            _approvalCommandHost.AutoScroll = true;
            _approvalCommandHost.Dock = DockStyle.Fill;
            _approvalCommandHost.Height = 40;
            _approvalCommandHost.MaximumSize = new Size(0, 130);
            _approvalCommandHost.Margin = new Padding(0, 0, 0, 8);
            _approvalCommandHost.Tag = "code";
            _approvalCommandHost.AccessibleName = "الأمر الدقيق ومسارات الهدف";
            _approvalCommand = MakeStaticWrapped("", 9.5f, false, "code", 24);
            _approvalCommand.LtrValue = true;
            _approvalCommand.Font = FontCache.Get("Consolas", 9.5f, false);
            _approvalCommand.Padding = new Padding(10, 7, 10, 7);
            _approvalCommand.Margin = new Padding(0);
            _approvalCommandHost.Controls.Add(_approvalCommand);
            _approvalCommandHost.Resize += delegate { LayoutStaticWrapped(); };
            t.Controls.Add(_approvalCommandHost, 0, 2);

            TableLayoutPanel buttons = new PlainTable { CellBorderStyle = TableLayoutPanelCellBorderStyle.None, BorderStyle = BorderStyle.None };
            buttons.RightToLeft = RightToLeft.No; // رفض عمود 0 يسارًا وموافقة عمود 1 يمينًا
            buttons.ColumnCount = 2;
            buttons.RowCount = 1;
            buttons.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            buttons.AutoSize = true;
            buttons.Margin = new Padding(0);
            buttons.Tag = "amberTint"; // خلفية الزرين كهرمانية لا بيضاء الزوايا
            buttons.Dock = DockStyle.Fill;
            buttons.Tag = null;
            buttons.BackColor = Color.Transparent;
            buttons.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50f));
            buttons.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50f));
            _approveBtn = MakeButton("موافق على التنفيذ", "approve");
            _approveBtn.Dock = DockStyle.Fill;
            _approveBtn.Radius = 999;
            _approveBtn.Font = FontCache.Get("Segoe UI", 10.5f, true);
            _approveBtn.Icon = IconKind.Check;
            _approveBtn.Padding = new Padding(12, 5, 12, 5);
            _approveBtn.Margin = new Padding(8, 0, 0, 0); // فجوة واحدة بين الزرين
            _approveBtn.Enabled = false; // يُفعّل بعد 900ms من ظهور كل بطاقة
            _approveBtn.AccessibleName = "موافق على التنفيذ";
            _approveBtn.Click += delegate { DecideApproval(true); };
            _rejectBtn = MakeButton("رفض (الافتراضي)", "reject");
            _rejectBtn.Dock = DockStyle.Fill;
            _rejectBtn.Radius = 999;
            _rejectBtn.Font = FontCache.Get("Segoe UI", 10.5f, true);
            _rejectBtn.Icon = IconKind.Close;
            _rejectBtn.Padding = new Padding(12, 5, 12, 5);
            _rejectBtn.Margin = new Padding(0);
            _rejectBtn.AccessibleName = "رفض (الافتراضي)";
            _rejectBtn.Click += delegate { DecideApproval(false); };
            // RTL يدوي: الموافقة يمينًا والرفض يسارًا فيزيائيًا
            buttons.Controls.Add(_rejectBtn, 0, 0);
            buttons.Controls.Add(_approveBtn, 1, 0);
            t.Controls.Add(buttons, 0, 3);
        }

        private Control BuildComposer()
        {
            TableLayoutPanel table = new PlainTable { CellBorderStyle = TableLayoutPanelCellBorderStyle.None, BorderStyle = BorderStyle.None };
            table.RightToLeft = RightToLeft.No;
            table.ColumnCount = 1;
            table.RowCount = 6;
            table.AutoSize = true;
            table.Dock = DockStyle.Fill;
            table.Padding = new Padding(16, 6, 16, 10); // مؤلف أدمج: المحادثة تأخذ الفرق
            table.Tag = "bg";
            table.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));

            // شريحة المرفق
            _attachChip = new RoundedPanel();
            _attachChip.RightToLeft = RightToLeft.No;
            _attachChip.ColumnCount = 1;
            _attachChip.RowCount = 1;
            _attachChip.AutoSize = true;
            _attachChip.Dock = DockStyle.Fill;
            _attachChip.Radius = 12;
            _attachChip.SuppressLightBorder = true;
            _attachChip.Padding = new Padding(12, 8, 12, 8);
            _attachChip.Margin = new Padding(0, 0, 0, 8);
            _attachChip.Tag = "panel";
            _attachChip.Visible = false;
            TableLayoutPanel chipTable = new PlainTable { CellBorderStyle = TableLayoutPanelCellBorderStyle.None, BorderStyle = BorderStyle.None };
            chipTable.RightToLeft = RightToLeft.No;
            chipTable.ColumnCount = 2;
            chipTable.AutoSize = true;
            chipTable.Dock = DockStyle.Fill;
            chipTable.Tag = null;
            chipTable.BackColor = Color.Transparent;
            chipTable.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            chipTable.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
            _attachLabel = MakeStaticWrapped("", 10.5f, false, "text", 150);
            MaterialButton attachCancel = MakeButton("إلغاء الإرفاق", null);
            attachCancel.Icon = IconKind.Close;
            attachCancel.Radius = 999;
            attachCancel.Click += delegate { ClearAttachment(); };
            chipTable.Controls.Add(attachCancel, 0, 0);
            chipTable.Controls.Add(_attachLabel, 1, 0);
            _attachChip.Controls.Add(chipTable, 0, 0);
            table.Controls.Add(_attachChip, 0, 0);

            // رقائق نوع الرسالة
            // رقائق قليلة ثابتة: FlowLayoutPanel هنا مقبول (ليس للمحادثة)
            FlowLayoutPanel chips = new PlainFlow();
            chips.RightToLeft = RightToLeft.No; // FlowDirection=RightToLeft أدناه صريح: أول عنصر أقصى اليمين
            chips.Anchor = AnchorStyles.Top | AnchorStyles.Right; // مجموعة الرقائق تحاذي اليمين
            chips.FlowDirection = FlowDirection.RightToLeft;
            chips.WrapContents = false;
            chips.AutoSize = true;
            chips.Tag = "pillHost"; // داخل حبة المؤلف نفسها: وحدة واحدة (حكم 4)
            chips.BackColor = Color.Transparent;
            chips.Margin = new Padding(0, 6, 0, 0);
            // تسمية مجموعة في جهة البدء (يمينًا) موسّطة عموديًا مع
            // الرقائق وبفجوة 12 قبل أول رقاقة (هامش تسمية 8 + هامش
            // رقاقة 4) وبين الرقائق 8 (4+4)
            Label chipsLabel = MakeLabel("نوع الرسالة", 8.5f, true, "muted");
            chipsLabel.Font = FontCache.GetSemibold(8.5f);
            chipsLabel.Anchor = AnchorStyles.None;
            chipsLabel.Margin = new Padding(8, 7, 0, 0);
            chips.Controls.Add(chipsLabel);
            _chipChat = MakeButton("كلام عادي", "chip");
            _chipChat.Icon = IconKind.Chat;       // E8BD
            _chipCommand = MakeButton("أمر تنفيذي", "chip");
            _chipCommand.Icon = IconKind.Command; // E756
            _chipCode = MakeButton("كود", "chip");
            _chipCode.Icon = IconKind.Code;       // E943
            _chipChat.Radius = 999; _chipChat.Padding = new Padding(12, 4, 12, 4);
            _chipCommand.Radius = 999; _chipCommand.Padding = new Padding(12, 4, 12, 4);
            _chipCode.Radius = 999; _chipCode.Padding = new Padding(12, 4, 12, 4);
            _chipChat.MinimumSize = new Size(0, Ui.S(30)); // رقائق 30
            _chipCommand.MinimumSize = new Size(0, Ui.S(30));
            _chipCode.MinimumSize = new Size(0, Ui.S(30));
            _chipChat.AccessibleName = "نوع الرسالة: كلام عادي";
            _chipCommand.AccessibleName = "نوع الرسالة: أمر تنفيذي";
            _chipCode.AccessibleName = "نوع الرسالة: كود";
            _chipChat.Click += delegate { SetMode("chat"); };
            _chipCommand.Click += delegate { SetMode("command"); };
            _chipCode.Click += delegate { SetMode("code"); };
            _chipChat.Margin = new Padding(4, 0, 4, 0);
            _chipCommand.Margin = new Padding(4, 0, 4, 0);
            _chipCode.Margin = new Padding(4, 0, 4, 0);
            chips.Controls.Add(_chipChat);
            chips.Controls.Add(_chipCommand);
            chips.Controls.Add(_chipCode);
            // تُضاف الرقائق داخل composerPill أدناه لا صفًا منفصلًا

            // لوحة الأمر التنفيذي: قائمة سماح فقط + وسائط JSON
            _commandPanel = new PlainPanel();
            _commandPanel.RightToLeft = RightToLeft.No;
            _commandPanel.AutoSize = true;
            _commandPanel.Dock = DockStyle.Fill;
            _commandPanel.Tag = "bg";
            _commandPanel.Margin = new Padding(0, 0, 0, 8);
            TableLayoutPanel cmdTable = new PlainTable { CellBorderStyle = TableLayoutPanelCellBorderStyle.None, BorderStyle = BorderStyle.None };
            cmdTable.RightToLeft = RightToLeft.No;
            cmdTable.ColumnCount = 3;
            cmdTable.RowCount = 2;
            cmdTable.AutoSize = true;
            cmdTable.Dock = DockStyle.Fill;
            cmdTable.Tag = "bg";
            cmdTable.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            cmdTable.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
            cmdTable.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            _actionCombo = new ComboBox();
            _actionCombo.DropDownStyle = ComboBoxStyle.DropDownList;
            _actionCombo.Items.AddRange(AllowlistedActions);
            _actionCombo.SelectedIndex = 0;
            _actionCombo.Tag = "input";
            _actionCombo.Font = FontCache.Get("Consolas", 9.75f, false);
            _actionCombo.RightToLeft = RightToLeft.No;
            _actionCombo.FlatStyle = FlatStyle.Flat;
            _actionCombo.SelectedIndexChanged += delegate { UpdateArgsHint(); };
            _argsInput = new TextBox();
            _argsInput.Text = "{}";
            _argsInput.Dock = DockStyle.Fill;
            _argsInput.Tag = "input";
            _argsInput.Font = FontCache.Get("Consolas", 9.75f, false);
            _argsInput.RightToLeft = RightToLeft.No;
            _argsInput.BorderStyle = BorderStyle.None;
            _argsHint = MakeLabel("", 9f, false, "muted");
            cmdTable.Controls.Add(_actionCombo, 0, 0);
            cmdTable.Controls.Add(_argsInput, 1, 0);
            cmdTable.Controls.Add(MakeLabel("وسائط JSON", 9f, false, "muted"), 2, 0);
            cmdTable.Controls.Add(_argsHint, 1, 1);
            _commandPanel.Controls.Add(cmdTable);
            table.Controls.Add(_commandPanel, 0, 1);

            // لوحة الكود: عنوان + لغة
            _codePanel = new PlainPanel();
            _codePanel.RightToLeft = RightToLeft.No;
            _codePanel.AutoSize = true;
            _codePanel.Dock = DockStyle.Fill;
            _codePanel.Tag = "bg";
            _codePanel.Margin = new Padding(0, 0, 0, 8);
            TableLayoutPanel codeTable = new PlainTable { CellBorderStyle = TableLayoutPanelCellBorderStyle.None, BorderStyle = BorderStyle.None };
            codeTable.RightToLeft = RightToLeft.No;
            codeTable.ColumnCount = 4;
            codeTable.AutoSize = true;
            codeTable.Dock = DockStyle.Fill;
            codeTable.Tag = "bg";
            codeTable.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 40f));
            codeTable.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            codeTable.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 60f));
            codeTable.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            _codeTitle = new TextBox();
            _codeTitle.RightToLeft = RightToLeft.Yes; // عنوان عربي
            _codeTitle.Dock = DockStyle.Fill;
            _codeTitle.Tag = "input";
            _codeTitle.BorderStyle = BorderStyle.None;
            _codeTitle.Font = FontCache.Get("Segoe UI", 10.5f, false);
            _codeLang = new TextBox();
            _codeLang.Dock = DockStyle.Fill;
            _codeLang.Tag = "input";
            _codeLang.Text = "PowerShell";
            _codeLang.RightToLeft = RightToLeft.No;
            _codeLang.BorderStyle = BorderStyle.None;
            _codeLang.Font = FontCache.Get("Consolas", 9.75f, false);
            // RTL يدوي: عنوان الكود يمينًا ثم اللغة يسارًا
            codeTable.Controls.Add(_codeLang, 0, 0);
            codeTable.Controls.Add(MakeLabel("اللغة:\u200F", 9f, false, "muted"), 1, 0);
            codeTable.Controls.Add(_codeTitle, 2, 0);
            codeTable.Controls.Add(MakeLabel("عنوان الكود:\u200F", 9f, false, "muted"), 3, 0);
            _codePanel.Controls.Add(codeTable);
            table.Controls.Add(_codePanel, 0, 2);

            // صف الإدخال والإرسال: حقل 44، إرسال دائرة 44 يسار الحقل في
            // نفس السطر (سهم معكوس لليسار)، ومشبك داخل يسار الحقل
            TableLayoutPanel sendRow = new PlainTable { CellBorderStyle = TableLayoutPanelCellBorderStyle.None, BorderStyle = BorderStyle.None };
            sendRow.RightToLeft = RightToLeft.No;
            sendRow.ColumnCount = 3;
            sendRow.AutoSize = true;
            sendRow.Dock = DockStyle.Fill;
            sendRow.Tag = "bg";
            // أعمدة صريحة بعرض الزر + هامشه: لا اعتماد على حجم مفضل
            // قد يضيق عن الزر فيقصّه أو يركّب المشبك فوقه
            sendRow.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, Ui.S(44) + 8));
            sendRow.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, Ui.S(36) + 8));
            sendRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
            _attachBtn = MakeButton("", null); // زر أيقونة دائري بلا نص
            _attachBtn.AccessibleName = "إرفاق ملف";
            _attachBtn.Icon = IconKind.Paperclip; // E723
            _attachBtn.Radius = 999;
            _attachBtn.Padding = new Padding(0);
            _attachBtn.MinimumSize = new Size(Ui.S(36), Ui.S(36));
            _attachBtn.MaximumSize = new Size(Ui.S(36), Ui.S(36));
            _attachBtn.Anchor = AnchorStyles.Left;
            _attachBtn.Margin = new Padding(0, 0, 8, 0);
            _attachBtn.Click += delegate { PickAttachment(); };
            _input = new TextBox();
            _input.RightToLeft = RightToLeft.Yes; // عربي افتراضيًا؛ وضع الكود يقلبه No
            _input.Multiline = true;
            _input.Height = Ui.S(44);
            _input.Dock = DockStyle.Fill;
            _input.Tag = "input";
            _input.Font = FontCache.Get("Segoe UI", 10.5f, false);
            // ScrollBars.Vertical في TextBox متعدد الأسطر يُظهر المسار
            // والأسهم دائمًا حتى وهو فارغ (لا وضع عند الحاجة في WinForms)،
            // والأولوية ألا أسهم في الإدخال الفارغ؛ النص الطويل يمرر
            // داخليًا مع المؤشر/العجلة. يبقى None عمدًا.
            _input.ScrollBars = ScrollBars.None;
            _input.BorderStyle = BorderStyle.None;
            // نص إرشادي مرسوم يدويًا شقيقًا للحقل في الخلية نفسها
            // (لا ابن حقل معطّل يُرسم باهتًا)، يختفي عند الكتابة/التركيز
            _input.AccessibleName = "نص الرسالة";
            _inputPlaceholder = new PlaceholderControl();
            _inputPlaceholder.Text = "اكتب رسالة لدان";
            _inputPlaceholder.Font = FontCache.Get("Segoe UI", 10.5f, false);
            _inputPlaceholder.Dock = DockStyle.Fill;
            _inputPlaceholder.Height = Ui.S(44);
            _inputPlaceholder.MaximumSize = new Size(0, Ui.S(44));
            _inputPlaceholder.Margin = new Padding(0);
            _inputPlaceholder.Tag = "placeholder";
            _inputPlaceholder.AccessibleName = "اكتب رسالة لدان";
            _inputPlaceholder.Click += delegate { _input.Focus(); };
            _input.TextChanged += delegate { UpdatePlaceholder(); };
            // الملصق ابن الحقل: إخفاؤه عند التركيز حتى لا يزاحم المؤشر
            // الوامض، وإظهاره عند فقد التركيز إن بقي الحقل فارغًا
            _input.GotFocus += delegate { _inputFocused = true; UpdatePlaceholder(); };
            _input.LostFocus += delegate { _inputFocused = false; UpdatePlaceholder(); };
            _sendBtn = MakeButton("", "accent"); // دائرة إرسال بلا نص
            _sendBtn.AccessibleName = "إرسال";
            _sendBtn.Icon = IconKind.Send; // سهم متجهي معكوس لليسار في RTL
            _sendBtn.Radius = 999;
            _sendBtn.Padding = new Padding(0);
            _sendBtn.MinimumSize = new Size(Ui.S(44), Ui.S(44));
            _sendBtn.MaximumSize = new Size(Ui.S(44), Ui.S(44));
            _sendBtn.Anchor = AnchorStyles.Left;
            _sendBtn.Margin = new Padding(0, 0, 8, 0);
            _sendBtn.Click += delegate { SendMessage(); };
            // فيزيائيًا: إرسال أقصى اليسار، ثم مشبك، ثم الحقل يمينًا
            sendRow.Controls.Add(_sendBtn, 0, 0);
            sendRow.Controls.Add(_attachBtn, 1, 0);
            // غلاف عادي: ترتيب z داخل خلية جدول أخفى الإرشادي خلف الحقل
            PlainPanel inputHost = new PlainPanel();
            inputHost.RightToLeft = RightToLeft.No;
            inputHost.Dock = DockStyle.Fill;
            inputHost.Height = Ui.S(44);
            inputHost.MaximumSize = new Size(0, Ui.S(44));
            inputHost.Margin = new Padding(0);
            inputHost.Tag = "pillHost";
            inputHost.BackColor = Color.Transparent;
            inputHost.Controls.Add(_input);
            inputHost.Controls.Add(_inputPlaceholder);
            _inputPlaceholder.BringToFront();
            sendRow.Controls.Add(inputHost, 2, 0);
            // نفس لون حقل الإدخال: خلفيات الأزرار الدائرية تُرسم بلون
            // الحبة لا بلون خلفية المحادثة (مستطيل حاد خلف الحبة)
            // مضيف شفاف: مستطيله كان يرسم زوايا حادة فوق حبة المؤلف
            // المدورة (خطوط أعلى/يسار في الفاتح)؛ الأزرار تأخذ لون الحبة
            sendRow.Tag = "pillHost";
            sendRow.BackColor = Color.Transparent;
            RoundedPanel composerPill = new RoundedPanel();
            composerPill.RightToLeft = RightToLeft.No;
            composerPill.ColumnCount = 1;
            composerPill.RowCount = 2; // إدخال + رقائق النوع في حاوية واحدة
            composerPill.AccessibleName = "المؤلف";
            composerPill.AccessibleRole = AccessibleRole.Grouping;
            composerPill.AutoSize = true;
            composerPill.Dock = DockStyle.Fill;
            composerPill.Radius = 16; // مؤلف 16
            composerPill.Shadow = false; // ظل الحبة كان مستطيلًا حادًا خلفها
            composerPill.SuppressLightBorder = false; // حدود توكن ناعمة تحدد حبة المؤلف في الوضعين
            composerPill.Tag = "input";
            composerPill.Padding = new Padding(12, 10, 12, 10);
            composerPill.Controls.Add(sendRow, 0, 0);
            composerPill.Controls.Add(chips, 0, 1);
            table.Controls.Add(composerPill, 0, 3);

            _composerStatus = MakeStaticWrapped("", 8.5f, false, "muted", 0);
            _composerStatus.Margin = new Padding(0, 8, 0, 0);
            _composerStatus.Visible = false; // فارغًا لا يحجز صفًا: المحادثة تأخذ ارتفاعه
            table.Controls.Add(_composerStatus, 0, 5);

            UpdateArgsHint();
            return table;
        }

        private void SetMode(string mode)
        {
            _mode = mode;
            UpdateChips();
            UpdateModePanels();
        }

        private void UpdatePlaceholder()
        {
            if (_inputPlaceholder == null || _input == null) return;
            _inputPlaceholder.Visible = !_inputFocused && _input.Text.Length == 0;
            // بلا نقاط حذف: اتجاهها ملتبس bidi في آخر سطر عربي
            if (_mode == "code")
            {
                _inputPlaceholder.Text = "الصق الكود هنا";
                _inputPlaceholder.Font = FontCache.Get("Segoe UI", 10.5f, false);
                _inputPlaceholder.RtlText = true;
            }
            else if (_mode == "command")
            {
                _inputPlaceholder.Text = "في وضع الأمر تُرسل الوسائط أعلاه، لا هذا النص";
                _inputPlaceholder.Font = FontCache.Get("Segoe UI", 10.5f, false);
                _inputPlaceholder.RtlText = true;
            }
            else
            {
                _inputPlaceholder.Text = "اكتب رسالة لدان";
                _inputPlaceholder.Font = FontCache.Get("Segoe UI", 10.5f, false);
                _inputPlaceholder.RtlText = true;
            }
            _inputPlaceholder.Invalidate();
        }

        private void UpdateModePanels()
        {
            if (_commandPanel != null) _commandPanel.Visible = (_mode == "command");
            if (_codePanel != null) _codePanel.Visible = (_mode == "code");
            if (_input != null)
            {
                _input.RightToLeft = (_mode == "code") ? RightToLeft.No : RightToLeft.Yes;
                _input.Font = (_mode == "code")
                    ? FontCache.Get("Consolas", 9.75f, false)
                    : FontCache.Get("Segoe UI", 10.5f, false);
            }
            UpdatePlaceholder();
        }

        private void UpdateChips()
        {
            StyleChip(_chipChat, _mode == "chat");
            StyleChip(_chipCommand, _mode == "command");
            StyleChip(_chipCode, _mode == "code");
            MaterialButton themeButton = _themeBtn as MaterialButton;
            if (themeButton != null)
            {
                themeButton.FillColor = PanelColor;
                themeButton.ForeColor = MutedColor;
                themeButton.BorderColor = BorderColor;
                themeButton.Invalidate();
            }
        }

        private void StyleChip(Button chipControl, bool on)
        {
            MaterialButton chip = chipControl as MaterialButton;
            if (chip == null) return;
            if (on)
            {
                chip.FillColor = Tokens.Primary;
                chip.ForeColor = Tokens.OnPrimary;
                chip.DisabledForeColor = Tokens.OnPrimaryContainer; // كأزرار accent معطّلًا
                chip.Font = FontCache.GetSemibold(9.5f); // مقياس الجسم الثانوي، داخل ارتفاع 30
                chip.BorderColor = Tokens.Primary;
            }
            else
            {
                chip.FillColor = PanelColor;
                chip.ForeColor = MutedColor;
                chip.DisabledForeColor = Color.Empty;
                chip.Font = FontCache.Get("Segoe UI", 9.5f, false);
                chip.BorderColor = BorderColor;
            }
            chip.Invalidate();
        }

        private void UpdateArgsHint()
        {
            if (_argsHint == null || _actionCombo == null) return;
            string action = Convert.ToString(_actionCombo.SelectedItem);
            string hint = "";
            if (action == "ping" || action == "diskfree") hint = "مثال: {}";
            else if (action == "list" || action == "read-text" || action == "hash" || action == "delete")
                hint = "مثال: {\"path\":\".\"} — الحذف والقراءة حساسان ويحتاجان موافقتك";
            else if (action == "tree") hint = "مثال: {\"path\":\".\",\"depth\":3}";
            else if (action == "find") hint = "مثال: {\"pattern\":\"*.txt\",\"path\":\".\"}";
            else if (action == "copy" || action == "move" || action == "zip")
                hint = "مثال: {\"source\":\"a.txt\",\"destination\":\"b.txt\"} — إجراء حساس يحتاج موافقتك";
            _argsHint.Text = hint + "  ·  كل المسارات داخل مجلد العمل فقط";
        }

        private void SetComposerStatus(string text, bool isError)
        {
            _composerStatus.Text = text;
            _composerStatus.Visible = text != null && text.Length > 0;
            _composerStatusIsError = isError;
            _composerStatus.ForeColor = isError ? Tokens.Error : MutedColor;
            LayoutStaticWrapped();
        }

        // الحالة: 0 جارٍ الاتصال / 1 متصل (أخضر) / 2 خطأ / 3 عرض تجريبي
        // (كهرماني: لا ادعاء اتصال حقيقي في العرض أبدًا)
        private void SetConnectionStatus(int state, string text, string detail, bool detailIsError)
        {
            _statusDot.DotColor = state == 1 ? Tokens.Success
                : state == 2 ? Tokens.Danger : Tokens.WarningText;
            _statusDot.Invalidate();
            _statusText.Text = text;
            _statusDetailIsError = detailIsError;
            _statusDetail.Text = detail;
            _statusDetail.ForeColor = detailIsError ? Tokens.Error : MutedColor;
            LayoutStaticWrapped();
        }

        // مرحلة الاستطلاع الحالية في بطاقة الحالة (من خيط الخلفية بأمان)
        private void ReportPollStage(string stage)
        {
            SafeBeginInvoke(delegate
            {
                if (_statusText == null) return;
                // استطلاع روتيني بعد نجاح: النقطة الخضراء وتفصيل
                // الطابور يبقيان كما هما، بلا وميض مرحلة كل دورة
                // (تسجيل المراحل في الملف لا يتغير)
                if (!_showPollStage) return;
                string title = _lastPollUtc == DateTime.MinValue
                    ? "جارٍ الاتصال بالمستودع..." : "متصل بالمستودع — جارٍ التحديث";
                SetConnectionStatus(0, title,
                    "\u200E" + RepoLabel() + "\u200E\r\nالمرحلة: " + stage, false);
            });
        }

        // ---------- GitHub API ----------

        // تحويل محلي آمن من القيم الحدية: MinValue.ToLocalTime قد ينقص
        // عن الحد مع إزاحة سالبة، وMaxValue قد يتجاوزه مع إزاحة موجبة،
        // وكلاهما يرمي ArgumentOutOfRangeException. الحارس + try معًا.
        private static string FormatLocal(DateTime utc, string format)
        {
            if (utc == DateTime.MinValue || utc == DateTime.MaxValue ||
                utc.Year <= 1 || utc.Year >= 9999)
                return "—";
            try
            {
                return utc.ToLocalTime().ToString(format, CultureInfo.InvariantCulture);
            }
            catch (ArgumentOutOfRangeException)
            {
                return "—";
            }
        }

        private void UpdateLastCheck()
        {
            string text = "آخر فحص: \u200E" + FormatLocal(_lastPollUtc, "HH:mm:ss") + "\u200E";
            if (_lastCheckLabel != null) _lastCheckLabel.Text = text;
            if (_headerCheckLabel != null) _headerCheckLabel.Text = text;
        }

        private static int ParseRetryAfter(HttpWebResponse resp)
        {
            if (resp == null) return 0;
            string header = resp.Headers["Retry-After"];
            if (string.IsNullOrEmpty(header)) return 0;
            int seconds;
            if (int.TryParse(header.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out seconds))
                return seconds < 0 ? 0 : seconds;
            DateTime when;
            if (DateTime.TryParse(header, CultureInfo.InvariantCulture,
                DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out when))
            {
                // تاريخ بعيد جدًا (Min/MaxValue من ترويسة شاذة): الطرح نفسه
                // داخل نطاق TimeSpan، لكن تحويل الثواني إلى int يفيض؛
                // نقيّد قبل التحويل (المتصل يقص التأخير عند 300 أصلًا)
                double diffSeconds = (when - DateTime.UtcNow).TotalSeconds;
                if (diffSeconds <= 0) return 0;
                if (diffSeconds > 3600) return 3600;
                return (int)Math.Ceiling(diffSeconds);
            }
            return 0;
        }

        private static string StatusText(int statusCode)
        {
            if (statusCode == 401) return "401 غير مصرّح: التوكن مرفوض أو منتهٍ، أعد إعداد النواة";
            if (statusCode == 403) return "403 ممنوع: صلاحية التوكن أو حد المعدل (rate limit)";
            if (statusCode == 429) return "429 تجاوز حد المعدل: انتظر قبل إعادة المحاولة";
            if (statusCode >= 300 && statusCode < 400)
                return statusCode + " إعادة توجيه غير متبعة عمدًا (حماية ترويسة Authorization)";
            return "HTTP " + statusCode;
        }

        // طلب واحد في كل مرة (قفل): الإرسال ينتظر الاستطلاع الجاري ولا
        // يوازيه. مهلة 30 ثانية لكل طلب. رمز الحالة يُفحص صراحة: غير
        // 2xx خطأ واضح برمزه (3xx أيضًا لأن إعادة التوجيه معطلة)،
        // و304 نجاح بلا تغيير عند إرسال ETag. كل مرحلة تُسجل بزمنها
        // ونوع الخطأ/حالته في window-errors.log — بلا توكن ولا ترويسات
        // ولا جسم ولا مسار.
        private GitHubResult GitHubRequest(string method, string path, string jsonBody, string etag, string stage)
        {
            lock (_apiGate)
            {
                System.Diagnostics.Stopwatch watch = System.Diagnostics.Stopwatch.StartNew();
                HttpWebRequest req = (HttpWebRequest)WebRequest.Create("https://api.github.com" + path);
                req.Method = method;
                req.AllowAutoRedirect = false; // لا إعادة توجيه تحمل ترويسة Authorization
                req.Timeout = 30000;
                req.ReadWriteTimeout = 30000;
                req.KeepAlive = true;
                req.ServicePoint.Expect100Continue = false;
                // الوكيل: إعداد النظام كما هو (لا تجاوز صامت)؛ يُسجل
                // وجوده فقط في سجل المرحلة لتشخيص مسار الشبكة
                string proxyMode = req.Proxy == null ? "none" : "system";
                req.UserAgent = "DanChannelWindow";
                req.Accept = "application/vnd.github+json";
                req.Headers["Authorization"] = "Bearer " + _token;
                req.Headers["X-GitHub-Api-Version"] = "2022-11-28";
                if (!string.IsNullOrEmpty(etag))
                    req.Headers["If-None-Match"] = etag;
                try
                {
                    if (jsonBody != null)
                    {
                        byte[] bytes = Encoding.UTF8.GetBytes(jsonBody);
                        req.ContentType = "application/json; charset=utf-8";
                        req.ContentLength = bytes.Length;
                        using (Stream stream = req.GetRequestStream())
                        {
                            stream.Write(bytes, 0, bytes.Length);
                        }
                    }
                    using (HttpWebResponse resp = (HttpWebResponse)req.GetResponse())
                    {
                        int statusCode = (int)resp.StatusCode;
                        GitHubResult result = new GitHubResult();
                        result.StatusCode = statusCode;
                        result.ETag = resp.Headers["ETag"] == null ? "" : resp.Headers["ETag"];
                        if (statusCode == 304)
                        {
                            result.NotModified = true;
                            ErrorLog.WriteInfo("poll-stage", stage + " " + method +
                                " status=304 notModified elapsedMs=" + watch.ElapsedMilliseconds +
                                " proxy=" + proxyMode);
                            return result;
                        }
                        if (statusCode < 200 || statusCode >= 300)
                        {
                            throw new GitHubException(
                                StatusText(statusCode), statusCode, ParseRetryAfter(resp));
                        }
                        using (StreamReader reader = new StreamReader(resp.GetResponseStream(), Encoding.UTF8))
                        {
                            result.Body = reader.ReadToEnd();
                        }
                        ErrorLog.WriteInfo("poll-stage", stage + " " + method +
                            " status=" + statusCode + " elapsedMs=" + watch.ElapsedMilliseconds +
                            " proxy=" + proxyMode);
                        return result;
                    }
                }
                catch (WebException ex)
                {
                    HttpWebResponse resp = ex.Response as HttpWebResponse;
                    int httpStatus = resp == null ? 0 : (int)resp.StatusCode;
                    if (httpStatus != 304)
                        ErrorLog.WriteInfo("poll-stage", stage + " " + method +
                            " FAILED elapsedMs=" + watch.ElapsedMilliseconds +
                            " exception=" + ex.GetType().FullName +
                            " webStatus=" + ex.Status + " httpStatus=" + httpStatus +
                            " proxy=" + proxyMode);
                    if (resp == null)
                        throw new GitHubException(ex.Message, 0, 0);
                    int statusCode = httpStatus;
                    int retryAfter = ParseRetryAfter(resp);
                    if (statusCode == 304)
                    {
                        // 304 عبر WebException نجاح بلا تغيير، لا فشل:
                        // يُسجل كما في مسار الرد الطبيعي أعلاه
                        ErrorLog.WriteInfo("poll-stage", stage + " " + method +
                            " status=304 notModified elapsedMs=" + watch.ElapsedMilliseconds +
                            " proxy=" + proxyMode);
                        GitHubResult notModified = new GitHubResult();
                        notModified.StatusCode = 304;
                        notModified.NotModified = true;
                        notModified.ETag = resp.Headers["ETag"] == null ? "" : resp.Headers["ETag"];
                        resp.Close();
                        return notModified;
                    }
                    string detail = StatusText(statusCode);
                    try
                    {
                        using (StreamReader reader = new StreamReader(resp.GetResponseStream(), Encoding.UTF8))
                        {
                            string body = reader.ReadToEnd();
                            if (body.Length > 300) body = body.Substring(0, 300);
                            if (body.Length > 0) detail = detail + " — " + body;
                        }
                    }
                    catch (Exception readEx)
                    {
                        detail = detail + " (" + readEx.Message + ")";
                    }
                    finally { resp.Close(); }
                    throw new GitHubException(detail, statusCode, retryAfter);
                }
                catch (GitHubException ghEx)
                {
                    ErrorLog.WriteInfo("poll-stage", stage + " " + method +
                        " FAILED elapsedMs=" + watch.ElapsedMilliseconds +
                        " exception=" + ghEx.GetType().FullName +
                        " httpStatus=" + ghEx.StatusCode + " proxy=" + proxyMode);
                    throw;
                }
                catch (Exception ex)
                {
                    ErrorLog.WriteInfo("poll-stage", stage + " " + method +
                        " FAILED elapsedMs=" + watch.ElapsedMilliseconds +
                        " exception=" + ex.GetType().FullName + " proxy=" + proxyMode);
                    throw;
                }
            }
        }

        private void PollNow()
        {
            if (_token == null) return;
            // تراجع أسي بعد فشل. لا AddSeconds على _pollBackoffUntilUtc:
            // قيمته الابتدائية MinValue وطرح ثانيتين منها يفيض ويرمي
            // ArgumentOutOfRangeException (انهيار مثبت على الجهاز).
            // المقارنة المعكوسة على UtcNow آمنة دائمًا، مع حارس صريح.
            if (_pollBackoffUntilUtc != DateTime.MinValue &&
                DateTime.UtcNow.AddSeconds(2) < _pollBackoffUntilUtc) return;
            if (Interlocked.Exchange(ref _polling, 1) == 1) return;
            ReportPollStage("جلب قائمة القضايا...");
            ThreadPool.QueueUserWorkItem(delegate
            {
                try
                {
                    bool commentsDeferred;
                    List<IssueModel> issues = FetchIssues(out commentsDeferred);
                    if (issues == null)
                    {
                        // 304: لا تغيير منذ آخر استطلاع (ETag)
                        SafeBeginInvoke(delegate
                        {
                            _pollFailures = 0;
                            _showPollStage = false;
                            _pollBackoffUntilUtc = DateTime.MinValue;
                            _pollTimer.Interval = PollIntervalSeconds * 1000;
                            _lastPollUtc = DateTime.UtcNow;
                            int openCount = 0;
                            foreach (IssueModel i in _issues) if (i.State == "open") openCount++;
                            UpdateLastCheck();
                            SetConnectionStatus(1, "متصل بالمستودع",
                                "\u200E" + RepoLabel() + "\u200E\r\nالطابور: " + openCount +
                                " قضية مفتوحة\r\nآخر استطلاع: \u200E" +
                                FormatLocal(_lastPollUtc, "HH:mm:ss") + "\u200E (بلا تغيير)", false);
                        });
                        return;
                    }
                    string signature = BuildSignature(issues);
                    SafeBeginInvoke(delegate
                    {
                        _pollFailures = 0;
                        _showPollStage = false;
                        _pollBackoffUntilUtc = DateTime.MinValue;
                        _pollTimer.Interval = PollIntervalSeconds * 1000;
                        _issues = issues;
                        _lastPollUtc = DateTime.UtcNow;
                        int open = 0;
                        foreach (IssueModel i in issues) if (i.State == "open") open++;
                        UpdateLastCheck();
                        SetConnectionStatus(1, "متصل بالمستودع",
                            "\u200E" + RepoLabel() + "\u200E\r\nالطابور: " + open +
                            " قضية مفتوحة\r\nآخر استطلاع: \u200E" +
                            FormatLocal(_lastPollUtc, "HH:mm:ss") + "\u200E", false);
                        if (commentsDeferred)
                        {
                            // أول نجاح كان قائمة فقط: استطلاع قريب لجلب
                            // التعليقات المؤجلة بدل انتظار الدورة الكاملة
                            _pollTimer.Stop();
                            _pollTimer.Interval = 2000;
                            _pollTimer.Start();
                        }
                        if (signature != _renderSignature)
                        {
                            _renderSignature = signature;
                            RenderIssues(false);
                        }
                        else
                        {
                            UpdateQueueList();
                        }
                    });
                }
                catch (Exception ex)
                {
                    string message = ex.Message;
                    GitHubException ghEx = ex as GitHubException;
                    int retryAfter = ghEx == null ? 0 : ghEx.RetryAfterSeconds;
                    SafeBeginInvoke(delegate
                    {
                        // تراجع يبدأ قصيرًا: 10،20،40،80،160،300 ثانية
                        // كحد أقصى، ويُصفّر عند أول نجاح (الفشل الأول
                        // العابر لا يستحق انتظار 40 ثانية).
                        // ترويسة Retry-After (403/429) تُحترم إن كانت أطول، بسقف 5 دقائق.
                        _pollFailures++;
                        _showPollStage = true; // المرحلة تظهر في إعادة المحاولة بعد الخطأ
                        int shift = _pollFailures - 1;
                        if (shift > 5) shift = 5;
                        int delaySeconds = 10 * (1 << shift);
                        if (retryAfter > delaySeconds) delaySeconds = retryAfter;
                        if (delaySeconds > 300) delaySeconds = 300;
                        _pollBackoffUntilUtc = DateTime.UtcNow.AddSeconds(delaySeconds);
                        _pollTimer.Interval = delaySeconds * 1000;
                        // جملة إعادة المحاولة أولًا حتى لا يقصّها جسم خطأ
                        // GitHub الطويل: تفصيل الحالة 4 أسطر فقط (عرض
                        // ~256 عند 9pt). ملخص الخطأ (الرمز + الجسم)
                        // مقصوص عند 120 حرفًا وسطر واحد فيأخذ ~3 أسطر،
                        // وجملة إعادة المحاولة المختصرة سطرًا واحدًا.
                        // القصّ للعرض هنا فقط؛ لا يُسجل الجسم ولا التوكن
                        // في window-errors.log (المرحلة/الرمز مسجلان أصلًا).
                        string summary = message == null ? "" :
                            message.Replace("\r", " ").Replace("\n", " ");
                        if (summary.Length > 120)
                            summary = summary.Substring(0, 119) + "…";
                        SetConnectionStatus(2, "خطأ في الاتصال بالمستودع",
                            "إعادة المحاولة بعد " + delaySeconds +
                            " ثانية · النواة مستقلة\r\n" + summary, true);
                    });
                }
                finally
                {
                    Interlocked.Exchange(ref _polling, 0);
                }
            });
        }

        private List<IssueModel> FetchIssues(out bool commentsDeferred)
        {
            commentsDeferred = false;
            // أول استطلاع ناجح لم يحدث بعد: طلب قائمة القضايا وحده،
            // وتُؤجل التعليقات (حتى 30 طلبًا متسلسلًا) لما بعد أول
            // نجاح، فلا تتراكم المهلات فوق بعضها في أول اتصال
            bool firstPoll = Interlocked.CompareExchange(ref _pollSucceededOnce, 0, 0) == 0;
            string path = "/repos/" + _owner + "/" + _repo +
                "/issues?state=all&per_page=30&sort=updated&direction=desc";
            GitHubResult response = GitHubRequest("GET", path, null, _issuesETag, "issues-list");
            if (response.NotModified) return null; // 304: القائمة كما هي
            // لا يُعتمد ETag الجديد إلا بعد نجاح جلب التعليقات أيضًا،
            // وإلا حجب 304 لاحق تحديثًا لم يكتمل. وفي أول استطلاع
            // التعليقات مؤجلة عمدًا: اعتماد ETag عندها يجعل استطلاع
            // المتابعة يرسل If-None-Match فيرد 304 فلا تُجلب التعليقات
            // أبدًا، لذا لا يُخزن إلا إذا لم تُؤجل تعليقات.
            string pendingETag = response.ETag;
            object parsed = JsonUtil.Create().DeserializeObject(response.Body);
            object[] array = parsed as object[];
            List<IssueModel> issues = new List<IssueModel>();
            if (array == null)
            {
                Interlocked.Exchange(ref _pollSucceededOnce, 1);
                return issues;
            }
            foreach (object item in array)
            {
                Dictionary<string, object> obj = JsonUtil.AsObject(item);
                if (obj == null) continue;
                if (JsonUtil.GetValue(obj, "pull_request") != null) continue;
                IssueModel issue = new IssueModel();
                issue.Id = JsonUtil.GetLong(obj, "id");
                issue.Number = JsonUtil.GetLong(obj, "number");
                issue.Title = JsonUtil.GetString(obj, "title");
                issue.Body = JsonUtil.GetString(obj, "body");
                issue.State = JsonUtil.GetString(obj, "state");
                issue.CreatedAt = JsonUtil.GetString(obj, "created_at");
                issue.UpdatedAt = JsonUtil.GetString(obj, "updated_at");
                issue.CommentsCount = (int)JsonUtil.GetLong(obj, "comments");
                Dictionary<string, object> user = JsonUtil.AsObject(JsonUtil.GetValue(obj, "user"));
                issue.Author = JsonUtil.GetString(user, "login");
                if (firstPoll)
                {
                    issue.Comments = new List<CommentModel>();
                    if (issue.CommentsCount > 0) commentsDeferred = true;
                }
                else
                {
                    issue.Comments = FetchCommentsCached(issue);
                }
                issues.Add(issue);
            }
            issues.Sort(delegate(IssueModel a, IssueModel b)
            {
                return string.Compare(a.CreatedAt, b.CreatedAt, StringComparison.Ordinal);
            });
            // تقليم ذاكرة التعليقات إلى القضايا الحالية فقط (آخر 30)
            HashSet<long> currentIds = new HashSet<long>();
            foreach (IssueModel issue in issues) currentIds.Add(issue.Id);
            List<long> staleIds = new List<long>();
            foreach (long cachedId in _commentCache.Keys)
                if (!currentIds.Contains(cachedId)) staleIds.Add(cachedId);
            foreach (long staleId in staleIds)
            {
                _commentCache.Remove(staleId);
                _commentCacheKey.Remove(staleId);
            }
            if (!commentsDeferred && pendingETag.Length > 0) _issuesETag = pendingETag;
            Interlocked.Exchange(ref _pollSucceededOnce, 1);
            return issues;
        }

        // التعليقات تُجلب فقط إذا تغيرت القضية منذ آخر مرة (id + updated_at + العدد)
        private List<CommentModel> FetchCommentsCached(IssueModel issue)
        {
            if (issue.CommentsCount <= 0) return new List<CommentModel>();
            string key = issue.UpdatedAt + "|" + issue.CommentsCount;
            string cachedKey;
            List<CommentModel> cached;
            if (_commentCacheKey.TryGetValue(issue.Id, out cachedKey) && cachedKey == key &&
                _commentCache.TryGetValue(issue.Id, out cached))
            {
                return cached;
            }
            ReportPollStage("جلب تعليقات القضية #" + issue.Number + "...");
            string path = "/repos/" + _owner + "/" + _repo + "/issues/" + issue.Number + "/comments?per_page=50";
            object parsed = JsonUtil.Create().DeserializeObject(
                GitHubRequest("GET", path, null, null, "comments-" + issue.Number).Body);
            object[] array = parsed as object[];
            List<CommentModel> comments = new List<CommentModel>();
            if (array != null)
            {
                foreach (object item in array)
                {
                    Dictionary<string, object> obj = JsonUtil.AsObject(item);
                    if (obj == null) continue;
                    CommentModel c = new CommentModel();
                    c.Id = JsonUtil.GetLong(obj, "id");
                    c.Body = JsonUtil.GetString(obj, "body");
                    c.CreatedAt = JsonUtil.GetString(obj, "created_at");
                    Dictionary<string, object> user = JsonUtil.AsObject(JsonUtil.GetValue(obj, "user"));
                    c.Author = JsonUtil.GetString(user, "login");
                    comments.Add(c);
                }
            }
            _commentCacheKey[issue.Id] = key;
            _commentCache[issue.Id] = comments;
            return comments;
        }

        private string BuildSignature(List<IssueModel> issues)
        {
            StringBuilder sb = new StringBuilder();
            foreach (IssueModel i in issues)
            {
                sb.Append(i.Id).Append(':').Append(i.UpdatedAt).Append(':')
                  .Append(i.State).Append(':').Append(i.CommentsCount).Append(':')
                  .Append(i.Comments == null ? 0 : i.Comments.Count).Append(';');
            }
            return sb.ToString();
        }

        private void UpdateQueueList()
        {
            _queueList.BeginUpdate();
            try
            {
                _queueList.Items.Clear();
                int openTotal = 0;
                foreach (IssueModel issue in _issues)
                {
                    if (issue.State != "open") continue;
                    openTotal++;
                    // سطر واحد + ملخص: لا شريط تمرير أصلي في الشريط الجانبي
                    if (_queueList.Items.Count < 1)
                        _queueList.Items.Add("#" + issue.Number + " · " + DescribeIssue(issue));
                }
                if (openTotal > 1)
                    _queueList.Items.Add("و" + (openTotal - 1) + " قضايا مفتوحة أخرى");
                bool empty = _queueList.Items.Count == 0;
                _queueList.Visible = !empty;
                if (_queueEmpty != null) _queueEmpty.Visible = empty;
            }
            finally
            {
                _queueList.EndUpdate();
            }
        }

        private string DescribeIssue(IssueModel issue)
        {
            Dictionary<string, object> msg = ParseMessage(issue.Body);
            if (msg == null) return SafeDisplaySingleLine(issue.Title);
            string type = JsonUtil.GetString(msg, "type");
            if (type == "command") return "أمر " + SafeDisplaySingleLine(JsonUtil.GetString(msg, "action"));
            if (type == "chat") return "كلام عادي";
            if (type == "code") return "كود";
            if (type == "file") return "مرفق " + SafeDisplayFileName(JsonUtil.GetString(msg, "name"));
            return type.Length > 0 ? SafeDisplaySingleLine(type) : SafeDisplaySingleLine(issue.Title);
        }

        private Dictionary<string, object> ParseMessage(string body)
        {
            if (string.IsNullOrEmpty(body)) return null;
            try { return JsonUtil.AsObject(JsonUtil.Create().DeserializeObject(body.Trim())); }
            catch (Exception) { return null; }
        }

        private Dictionary<string, object> ParseResultComment(CommentModel comment)
        {
            string body = comment.Body;
            int start = body.LastIndexOf("```json", StringComparison.Ordinal); // آخر كتلة هي نتيجة النواة
            if (start < 0) return null;
            start += "```json".Length;
            int end = body.IndexOf("```", start, StringComparison.Ordinal);
            if (end < 0) return null;
            string json = body.Substring(start, end - start).Trim();
            try
            {
                Dictionary<string, object> result = JsonUtil.AsObject(JsonUtil.Create().DeserializeObject(json));
                if (result != null && JsonUtil.GetString(result, "type") == "result") return result;
                return null;
            }
            catch (Exception) { return null; }
        }

        // ---------- عرض الكتل (عناصر افتراضية، لا عناصر تحكم) ----------

        private static string CapDisplay(string text, int max)
        {
            if (text == null) return "";
            if (text.Length <= max) return text;
            return text.Substring(0, max) + "\r\n... [النص مقصوص للعرض، زر النسخ ينسخه كاملًا]";
        }

        private static string FormatIssueTime(string isoUtc)
        {
            DateTime when;
            if (DateTime.TryParse(isoUtc, CultureInfo.InvariantCulture,
                DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out when))
            {
                string local = FormatLocal(when, "yyyy-MM-dd HH:mm");
                return local == "—" ? "" : "\u200E" + local + "\u200E";
            }
            return "";
        }

        private void RenderIssues(bool force)
        {
            if (_chat == null) return;
            List<ChatItem> items = new List<ChatItem>();
            if (_issues.Count == 0)
            {
                ChatItem empty = new ChatItem();
                empty.Kind = ChatItemKind.Empty;
                empty.Header = "قناة دان";
                empty.Body = _startupError.Length > 0
                    ? "النافذة لا تستطيع الاتصال. راجع رسالة الخطأ في الشريط الجانبي."
                    : "لا رسائل بعد. اكتب أول رسالة من الأسفل، أو انتظر أول استطلاع.";
                empty.CopyText = empty.Body;
                items.Add(empty);
            }
            foreach (IssueModel issue in _issues)
            {
                items.Add(BuildIssueItem(issue));
            }
            // حفظ موضع التمرير داخل SetItems: لا قفز للأسفل إلا إن كان
            // المستخدم عنده أصلًا (سلوك L13 محفوظ في القائمة الافتراضية)
            _chat.SetItems(items);
            UpdateQueueList();
        }

        private ChatItem BuildIssueItem(IssueModel issue)
        {
            Dictionary<string, object> msg = ParseMessage(issue.Body);
            Dictionary<string, object> result = null;
            foreach (CommentModel c in issue.Comments)
            {
                Dictionary<string, object> r = ParseResultComment(c);
                if (r != null) result = r;
            }
            string stateText = issue.State == "open" ? "مفتوحة" : "مغلقة";
            string who = SafeDisplaySingleLine(issue.Author.Length > 0 ? issue.Author : "قضية");
            string when = FormatIssueTime(issue.CreatedAt);
            string timePart = when.Length > 0 ? " · " + when : "";
            // بيانات السطر الثاني: قضية/حالة/وقت منفصلة عن المؤلف/النوع
            // سطر بيانات هادئ قصير: رقم/حالة/وقت معزول، بلا كلمة زائدة
            string metaPart = "#" + issue.Number + " · " + stateText + timePart;
            string resultLine = SafeDisplayText(ResultLine(issue, result));

            ChatItem item = new ChatItem();
            DateTime createdUtc;
            if (DateTime.TryParse(issue.CreatedAt, CultureInfo.InvariantCulture,
                DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal,
                out createdUtc))
                item.TimeUtc = createdUtc;
            item.Secondary = resultLine;
            // الإسناد من حقل sender في حمولة القضية وحدها، بقيمة دقيقة:
            // "sherif" أو "dan"؛ الغائب/المجهول/غير النصي محايد. تعليق
            // النتيجة لا يغيّر مرسل القضية ولا يُستنتج من نوعها أبدًا،
            // فالقضايا القديمة (ومنها ping المنفذة) تظهر محايدة بصدق.
            if (msg != null)
            {
                string sender = JsonUtil.GetString(msg, "sender");
                if (sender == "sherif") item.Sender = ChatSender.Sherif;
                else if (sender == "dan") item.Sender = ChatSender.Dan;
            }

            // اسم العرض موحّد: دان/شريف من حقل sender، لا اسم دخول لاتيني
            if (item.Sender == ChatSender.Dan) who = "دان";
            else if (item.Sender == ChatSender.Sherif) who = "شريف";

            if (msg == null)
            {
                item.Kind = ChatItemKind.Raw;
                item.Header = who + " · نص غير مفهوم كبروتوكول";
                item.SubHeader = metaPart;
                item.Body = CapDisplay(SafeDisplayText(issue.Title + "\r\n" + issue.Body), 12000);
                item.CopyText = issue.Title + "\r\n" + issue.Body;
                return item;
            }

            string type = JsonUtil.GetString(msg, "type");
            if (type == "chat")
            {
                string text = JsonUtil.GetString(msg, "text");
                item.Kind = ChatItemKind.Chat;
                item.Header = who + " · كلام عادي";
                item.SubHeader = metaPart;
                item.Body = CapDisplay(SafeDisplayText(text), 12000);
                item.CopyText = text;
                return item;
            }
            if (type == "command")
            {
                string action = JsonUtil.GetString(msg, "action");
                object args = JsonUtil.GetValue(msg, "args");
                string argsJson = args == null ? "{}" : JsonUtil.Create().Serialize(args);
                string commandText = action + " " + argsJson;
                item.Kind = ChatItemKind.Command;
                item.Header = who + " · أمر تنفيذي";
                item.SubHeader = metaPart;
                item.Body = CapDisplay(SafeDisplayText(commandText), 12000);
                item.BodyIsCode = true;
                item.CopyText = commandText;
                Dictionary<string, object> data = result == null
                    ? null : JsonUtil.AsObject(JsonUtil.GetValue(result, "data"));
                string dataText = JsonUtil.GetString(data, "text");
                if (dataText.Length > 0)
                {
                    item.Extra = CapDisplay(SafeDisplayText(dataText), 4000);
                    item.ExtraIsCode = true;
                    item.CopyText = commandText + "\r\n" + dataText;
                }
                return item;
            }
            if (type == "code")
            {
                string language = SafeDisplaySingleLine(JsonUtil.GetString(msg, "language"));
                string title = SafeDisplaySingleLine(JsonUtil.GetString(msg, "title"));
                string text = JsonUtil.GetString(msg, "text");
                string subHeader = metaPart;
                if (language.Length > 0) subHeader += " · " + language;
                if (title.Length > 0) subHeader += " · " + title;
                item.Kind = ChatItemKind.Code;
                item.Header = who + " · كود للمراجعة";
                item.SubHeader = subHeader;
                item.Body = CapDisplay(SafeDisplayText(text), 12000);
                item.BodyIsCode = true;
                item.CopyText = text;
                return item;
            }
            if (type == "file")
            {
                string name = JsonUtil.GetString(msg, "name");
                long size = JsonUtil.GetLong(msg, "size");
                string base64 = JsonUtil.GetString(msg, "contentBase64");
                string safeName = SafeDisplayFileName(name);
                string realExt = Path.GetExtension(safeName);
                string sizeText;
                if (base64.Length > 45056)
                {
                    sizeText = "أكبر من الحد الأقصى 30 كيلوبايت، لن يُحفظ";
                }
                else
                {
                    try
                    {
                        long actualSize = Convert.FromBase64String(base64).Length;
                        sizeText = FormatSize(actualSize) + " فعليًا";
                        if (size != actualSize)
                            sizeText += " (المعلن " + FormatSize(size) + " لا يطابق)";
                    }
                    catch (Exception) { sizeText = "محتوى base64 غير صالح"; }
                }
                item.Kind = ChatItemKind.File;
                item.Header = who + " · مرفق";
                item.SubHeader = metaPart;
                item.Body = safeName + "\r\nالامتداد الحقيقي: " +
                    (realExt.Length > 0 ? realExt : "بلا امتداد") +
                    " · مرفق · " + sizeText + " · الحفظ في inbox يحتاج موافقتك في النواة";
                item.CopyText = safeName + " · " + sizeText;
                item.FileName = name;
                item.FileBase64 = base64;
                return item;
            }

            item.Kind = ChatItemKind.Raw;
            item.Header = who + " · نوع غير معروف (" + SafeDisplaySingleLine(type) + ")";
            item.SubHeader = metaPart;
            item.Body = CapDisplay(SafeDisplayText(issue.Body), 12000);
            item.BodyIsCode = true;
            item.CopyText = issue.Body;
            return item;
        }

        private string ResultLine(IssueModel issue, Dictionary<string, object> result)
        {
            if (result != null)
            {
                string status = JsonUtil.GetString(result, "status");
                string summary = JsonUtil.GetString(result, "summary");
                string label = status;
                if (status == "done") label = "تم";
                else if (status == "rejected") label = "رُفض";
                else if (status == "failed") label = "فشل";
                else if (status == "unsupported") label = "غير مدعوم";
                return "النواة: " + label + " (" + status + ") — " + summary;
            }
            if (issue.State == "open") return "بانتظار النواة (تفحص كل 45 ثانية تقريبًا)...";
            return "أُغلقت دون تعليق نتيجة معروف.";
        }

        private static string FormatSize(long bytes)
        {
            if (bytes < 1024) return bytes + " بايت";
            double kb = bytes / 1024.0;
            return kb.ToString("0.0", CultureInfo.InvariantCulture) + " كيلوبايت";
        }

        private void SaveAttachmentCopy(string name, string base64)
        {
            try
            {
                // حد طول base64 قبل الفك (نفس حد النواة)، ثم حد الحجم الفعلي بعده
                if (string.IsNullOrEmpty(base64) || base64.Length > 45056)
                {
                    SetComposerStatus("المرفق فارغ أو أكبر من الحد الأقصى 30 كيلوبايت، لم يُحفظ.", true);
                    return;
                }
                byte[] bytes = Convert.FromBase64String(base64);
                if (bytes.Length == 0)
                {
                    // base64 مسافات فقط يفك إلى 0 بايت: لا ملف فارغ يُحفظ
                    SetComposerStatus("المرفق فارغ فعليًا (0 بايت بعد الفك)، لم يُحفظ.", true);
                    return;
                }
                if (bytes.Length > MaxFileBytes)
                {
                    SetComposerStatus("المرفق فعليًا " + FormatSize(bytes.Length) +
                        "، أكبر من الحد الأقصى 30 كيلوبايت، لم يُحفظ.", true);
                    return;
                }
                using (SaveFileDialog dialog = new SaveFileDialog())
                {
                    dialog.FileName = SafeDisplayFileName(name);
                    dialog.Title = "حفظ نسخة من المرفق (" + FormatSize(bytes.Length) + " فعليًا)";
                    if (dialog.ShowDialog(this) != DialogResult.OK) return;
                    File.WriteAllBytes(dialog.FileName, bytes);
                    SetComposerStatus("حُفظت نسخة (" + FormatSize(bytes.Length) +
                        " فعليًا) في: " + dialog.FileName, false);
                }
            }
            catch (Exception ex)
            {
                SetComposerStatus("تعذر حفظ المرفق: " + ex.Message, true);
            }
        }

        // ---------- الإرفاق والإرسال ----------

        private void PickAttachment()
        {
            using (OpenFileDialog dialog = new OpenFileDialog())
            {
                dialog.Title = "إرفاق ملف (الحد الأقصى 30 كيلوبايت)";
                dialog.CheckFileExists = true;
                if (dialog.ShowDialog(this) != DialogResult.OK) return;
                try
                {
                    FileInfo info = new FileInfo(dialog.FileName);
                    if (info.Length == 0)
                    {
                        SetComposerStatus("الملف فارغ (0 بايت) ولا يمكن إرساله، لم يُرفق.", true);
                        return;
                    }
                    if (info.Length > MaxFileBytes)
                    {
                        SetComposerStatus("الملف " + FormatSize(info.Length) +
                            " أكبر من الحد الأقصى 30 كيلوبايت، لم يُرفق.", true);
                        return;
                    }
                    _attachBytes = File.ReadAllBytes(dialog.FileName);
                    if (_attachBytes.Length > MaxFileBytes)
                    {
                        _attachBytes = null;
                        SetComposerStatus("الملف أكبر من الحد الأقصى 30 كيلوبايت، لم يُرفق.", true);
                        return;
                    }
                    _attachName = info.Name;
                    _attachLabel.Text = "\u200E" + SafeDisplayFileName(_attachName) +
                        "\u200E · \u200E" + FormatSize(_attachBytes.Length) +
                        "\u200E · جاهز للإرسال";
                    _attachChip.Visible = true;
                    LayoutStaticWrapped();
                    SetComposerStatus("سيُرسل المرفق قضية file؛ حفظه في inbox يحتاج موافقتك عند وصوله للنواة.", false);
                }
                catch (Exception ex)
                {
                    _attachBytes = null;
                    SetComposerStatus("تعذر قراءة الملف: " + ex.Message, true);
                }
            }
        }

        private void ClearAttachment()
        {
            _attachBytes = null;
            _attachName = "";
            _attachChip.Visible = false;
        }

        private static string Truncate(string text, int max)
        {
            string clean = text.Replace("\r", " ").Replace("\n", " ").Trim();
            if (clean.Length > max) return clean.Substring(0, max);
            return clean;
        }

        private void SendMessage()
        {
            if (_token == null)
            {
                SetComposerStatus(_startupError, true);
                return;
            }
            Dictionary<string, object> payload = new Dictionary<string, object>();
            string title;
            bool sendingFile = _attachBytes != null;
            try
            {
                if (sendingFile)
                {
                    payload["v"] = 1;
                    payload["sender"] = "sherif"; // مرسل صريح، النواة تتجاهل المجهول
                    payload["type"] = "file";
                    payload["name"] = _attachName;
                    payload["size"] = _attachBytes.Length;
                    payload["contentBase64"] = Convert.ToBase64String(_attachBytes);
                    title = "[file] " + Truncate(SafeDisplayFileName(_attachName), 70);
                }
                else if (_mode == "chat")
                {
                    string text = _input.Text;
                    if (text.Trim().Length == 0)
                    {
                        SetComposerStatus("اكتب رسالة أولًا.", true);
                        return;
                    }
                    payload["v"] = 1;
                    payload["sender"] = "sherif"; // مرسل صريح، النواة تتجاهل المجهول
                    payload["type"] = "chat";
                    payload["text"] = text;
                    title = "[chat] " + Truncate(text, 70);
                }
                else if (_mode == "code")
                {
                    string text = _input.Text;
                    if (text.Trim().Length == 0)
                    {
                        SetComposerStatus("الصق الكود أولًا.", true);
                        return;
                    }
                    payload["v"] = 1;
                    payload["sender"] = "sherif"; // مرسل صريح، النواة تتجاهل المجهول
                    payload["type"] = "code";
                    payload["language"] = _codeLang.Text.Trim();
                    payload["title"] = _codeTitle.Text.Trim();
                    payload["text"] = text;
                    title = "[code] " + Truncate(_codeTitle.Text.Trim().Length > 0 ? _codeTitle.Text : text, 70);
                }
                else
                {
                    string action = Convert.ToString(_actionCombo.SelectedItem);
                    object argsParsed;
                    try
                    {
                        argsParsed = JsonUtil.Create().DeserializeObject(_argsInput.Text.Trim());
                    }
                    catch (Exception ex)
                    {
                        SetComposerStatus("وسائط JSON غير صالحة: " + ex.Message, true);
                        return;
                    }
                    Dictionary<string, object> args = JsonUtil.AsObject(argsParsed);
                    if (args == null)
                    {
                        SetComposerStatus("الوسائط يجب أن تكون كائن JSON مثل {\"path\":\".\"} وليست قائمة أو نصًا.", true);
                        return;
                    }
                    payload["v"] = 1;
                    payload["sender"] = "sherif"; // مرسل صريح، النواة تتجاهل المجهول
                    payload["type"] = "command";
                    payload["action"] = action;
                    payload["args"] = args;
                    title = "[command] " + action;
                }
            }
            catch (Exception ex)
            {
                SetComposerStatus("تعذر تجهيز الرسالة: " + ex.Message, true);
                return;
            }

            Dictionary<string, object> issueBody = new Dictionary<string, object>();
            issueBody["title"] = title;
            issueBody["body"] = JsonUtil.Create().Serialize(payload);
            string requestJson = JsonUtil.Create().Serialize(issueBody);
            string path = "/repos/" + _owner + "/" + _repo + "/issues";

            if (Interlocked.Exchange(ref _sending, 1) == 1)
            {
                SetComposerStatus("إرسال سابق ما زال جاريًا، انتظر اكتماله. نصك محفوظ.", true);
                return;
            }
            _sendBtn.Enabled = false;
            SetComposerStatus("جارٍ الإرسال...", false);
            ThreadPool.QueueUserWorkItem(delegate
            {
                try
                {
                    // طلب واحد في كل مرة: ينتظر أي استطلاع جارٍ (قفل GitHubRequest)
                    GitHubResult response = GitHubRequest("POST", path, requestJson, null, "send-message");
                    Dictionary<string, object> created = JsonUtil.AsObject(JsonUtil.Create().DeserializeObject(response.Body));
                    long number = JsonUtil.GetLong(created, "number");
                    if (number <= 0)
                        throw new InvalidOperationException(
                            "رد GitHub بلا رقم قضية (HTTP " + response.StatusCode + ")، لم يُعتبر إرسالًا ناجحًا");
                    SafeBeginInvoke(delegate
                    {
                        _pollFailures = 0;
                        _pollBackoffUntilUtc = DateTime.MinValue;
                        _sendBtn.Enabled = true;
                        if (sendingFile)
                        {
                            ClearAttachment();
                            SetComposerStatus("أُرسل المرفق قضية #" + number +
                                ". نصك في خانة الإدخال محفوظ كما هو إن أردت إرساله بعده.", false);
                        }
                        else
                        {
                            if (_mode != "command") _input.Text = "";
                            SetComposerStatus("أُرسلت القضية #" + number + ". النواة ستعالجها في دورتها التالية.", false);
                        }
                        PollNow();
                    });
                }
                catch (Exception ex)
                {
                    string message = ex.Message;
                    SafeBeginInvoke(delegate
                    {
                        _sendBtn.Enabled = true;
                        SetComposerStatus("فشل الإرسال، نصك محفوظ: " + message, true);
                    });
                }
                finally
                {
                    Interlocked.Exchange(ref _sending, 0);
                }
            });
        }

        // ---------- نبض النافذة والموافقة ----------

        private void AtomicWriteText(string path, string text)
        {
            string tempPath = path + ".tmp." + System.Diagnostics.Process.GetCurrentProcess().Id;
            File.WriteAllText(tempPath, text, new UTF8Encoding(false));
            try
            {
                if (File.Exists(path)) File.Replace(tempPath, path, null);
                else File.Move(tempPath, path);
            }
            catch (Exception)
            {
                try { if (File.Exists(tempPath)) File.Delete(tempPath); }
                catch (Exception deleteEx) { System.Diagnostics.Debug.WriteLine(deleteEx.Message); }
                throw;
            }
        }

        private void WriteHeartbeat()
        {
            try
            {
                Dictionary<string, object> heartbeat = new Dictionary<string, object>();
                heartbeat["v"] = 1;
                heartbeat["app"] = "DanChannelWindow";
                heartbeat["utc"] = DateTime.UtcNow.ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture);
                AtomicWriteText(Path.Combine(_baseDir, "gui-heartbeat.json"), JsonUtil.Create().Serialize(heartbeat));
                _heartbeatLabel.Text = "نبض النافذة: \u200E" + DateTime.Now.ToString("HH:mm:ss") + "\u200E";
            }
            catch (Exception ex)
            {
                _heartbeatLabel.Text = "تعذر كتابة نبض النافذة: " + ex.Message;
            }
        }

        // كتلة LTR للأمر الدقيق ومسارات الهدف من ملخص النواة نفسه:
        // الإجراء + وسائط JSON كما وردت حرفيًا، ومجلد العمل، وكل
        // مسار هدف (path/source/destination) مطلقًا إن أمكن. عرض فقط:
        // لا يغيّر nonce/بصمة/قرارًا أبدًا.
        private static string ApprovalCommandBlock(string action, string summary)
        {
            string safeAction = SafeDisplaySingleLine(action);
            string text = summary == null ? "" : summary;
            string argsJson = null;
            string workdir = "";
            string[] lines = text.Replace("\r\n", "\n").Replace("\r", "\n").Split('\n');
            foreach (string line in lines)
            {
                if (line.StartsWith("الوسائط: ")) argsJson = line.Substring(9);
                else if (line.StartsWith("مجلد العمل: ")) workdir = line.Substring(12).Trim();
            }
            StringBuilder sb = new StringBuilder();
            if (argsJson != null)
            {
                sb.Append(safeAction).Append(" ").Append(SafeDisplayText(argsJson));
                if (workdir.Length > 0)
                    sb.Append("\r\nworkdir: ").Append(SafeDisplaySingleLine(workdir));
                try
                {
                    Dictionary<string, object> args = JsonUtil.AsObject(
                        JsonUtil.Create().DeserializeObject(argsJson));
                    string[] keys = new string[] { "path", "source", "destination", "name" };
                    foreach (string key in keys)
                    {
                        string value = JsonUtil.GetString(args, key);
                        if (value.Length == 0) continue;
                        string shown = SafeDisplaySingleLine(value);
                        bool rooted = shown.IndexOf(':') > 0 ||
                            shown.StartsWith("\\\\") || shown.StartsWith("/");
                        if (!rooted && workdir.Length > 0 &&
                            (key == "path" || key == "source" || key == "destination"))
                            shown = SafeDisplaySingleLine(workdir) + "\\" +
                                shown.Replace('/', '\\');
                        sb.Append("\r\ntarget ").Append(key).Append(": ").Append(shown);
                    }
                }
                catch (Exception ex)
                {
                    System.Diagnostics.Debug.WriteLine(ex.Message);
                }
            }
            else
            {
                // ملخص ملف/نواة أقدم: الإجراء ثم سطور الملخص كما وردت
                sb.Append(safeAction);
                string safeSummary = SafeDisplayText(text).Trim();
                if (safeSummary.Length > 0)
                    sb.Append("\r\n").Append(safeSummary);
            }
            return sb.ToString();
        }

        private void CheckApprovalRequest()
        {
            string requestPath = Path.Combine(_baseDir, "approval-request.json");
            try
            {
                if (!File.Exists(requestPath))
                {
                    if (_approvalPanel.Visible)
                    {
                        _approvalPanel.Visible = false;
                        _approvalNonce = null;
                        _approvalCommandHash = "";
                        AcceptButton = null;
                        _approveEnableTimer.Stop();
                    }
                    return;
                }
                Dictionary<string, object> request = JsonUtil.AsObject(
                    JsonUtil.Create().DeserializeObject(File.ReadAllText(requestPath, Encoding.UTF8)));
                if (request == null) return;
                string nonce = JsonUtil.GetString(request, "nonce");
                string expiresText = JsonUtil.GetString(request, "expiresUtc");
                DateTime expires;
                if (nonce.Length == 0 ||
                    !DateTime.TryParse(expiresText, CultureInfo.InvariantCulture,
                        DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out expires))
                {
                    return;
                }
                if (DateTime.UtcNow >= expires)
                {
                    // طلب منتهي: تُخفى البطاقة ولا يُرسل أي رد
                    _approvalPanel.Visible = false;
                    _approvalNonce = null;
                    _approvalCommandHash = "";
                    AcceptButton = null;
                    _approveEnableTimer.Stop();
                    return;
                }
                if (nonce != _approvalNonce)
                {
                    _approvalNonce = nonce;
                    _approvalExpiresUtc = expires;
                    _approvalDecided = false;
                    string action = JsonUtil.GetString(request, "action");
                    long issue = JsonUtil.GetLong(request, "issue");
                    string summary = JsonUtil.GetString(request, "argsSummary");
                    string author = SafeDisplaySingleLine(JsonUtil.GetString(request, "author"));
                    _approvalCommandHash = JsonUtil.GetString(request, "commandHash").Trim().ToLowerInvariant();
                    string hashPrefix = _approvalCommandHash.Length >= 12
                        ? _approvalCommandHash.Substring(0, 12) : _approvalCommandHash;
                    _approvalTitle.Text = "طلب موافقة — " + SafeDisplaySingleLine(action) + " · قضية #" + issue;
                    bool argsTruncated = summary.IndexOf(
                        "الوسائط أطول من أن تُعرض كاملة", StringComparison.Ordinal) >= 0;
                    // شرح عربي منفصل عن الأمر الدقيق LTR أدناه
                    _approvalBody.Text =
                        (argsTruncated
                            ? "تنبيه: الوسائط مقصوصة في هذا العرض عند 4000 حرف ولا ترى باقيها — الرفض هو الخيار الآمن.\r\n"
                            : "") +
                        "الطالب (مؤلف القضية): " +
                        (author.Length > 0 ? author : "غير معروف (نواة أقدم لا ترسله)") +
                        "\r\nبصمة الأمر (commandHash): " +
                        (hashPrefix.Length > 0 ? hashPrefix + "\u2026" : "مفقودة — النواة سترفض الرد") +
                        "\r\nالموافقة تنفذ فورًا في النواة. الرفض هو الافتراضي، وانتهاء العد يعني رفضًا.";
                    _approvalCommand.Text = ApprovalCommandBlock(action, summary);
                    // الرفض فعال فورًا؛ الموافقة بعد 900ms حتى لا تلتقط نقرة
                    // كانت موجهة لزر الإرسال قبل إزاحة التخطيط بظهور البطاقة
                    _approveBtn.Enabled = false;
                    _rejectBtn.Enabled = true;
                    _approvalPanel.Visible = true;
                    _approvalPanel.PerformLayout();
                    LayoutStaticWrapped();
                    _approvalPanel.Invalidate();
                    AcceptButton = _rejectBtn; // Enter يرفض، لا يوافق أبدًا
                    // لا سرقة تركيز من أي خانة كتابة في المؤلف
                    bool typing = (_input != null && _input.Focused) ||
                        (_argsInput != null && _argsInput.Focused) ||
                        (_codeTitle != null && _codeTitle.Focused) ||
                        (_codeLang != null && _codeLang.Focused);
                    if (!typing) _rejectBtn.Focus();
                    _approveEnableTimer.Stop();
                    _approveEnableTimer.Start();
                }
                if (!_approvalDecided)
                {
                    // حارس MinValue + تقييد قبل تحويل int (انتهاء بعيد شاذ)
                    double remainingSeconds = _approvalExpiresUtc == DateTime.MinValue
                        ? 0 : (_approvalExpiresUtc - DateTime.UtcNow).TotalSeconds;
                    if (remainingSeconds < 0) remainingSeconds = 0;
                    if (remainingSeconds > 86400) remainingSeconds = 86400;
                    int remaining = (int)Math.Ceiling(remainingSeconds);
                    _approvalCountdown.Text = "بانتظار قرارك · يتبقى " + remaining + " ثانية ثم يُرفض تلقائيًا";
                    LayoutStaticWrapped(); // تصحيح ذاتي للعرض بعد أول تخطيط فعلي
                }
            }
            catch (Exception ex)
            {
                // ملف يُستبدل ذريًا أثناء القراءة أو JSON تالف: ننتظر الدورة التالية
                System.Diagnostics.Debug.WriteLine(ex.Message);
            }
        }

        private void DecideApproval(bool approve)
        {
            if (_approvalNonce == null || _approvalDecided) return;
            if (approve && !_approveBtn.Enabled) return; // فترة الأمان الأولى
            if (DateTime.UtcNow >= _approvalExpiresUtc)
            {
                _approvalCountdown.Text = "انتهت المهلة، لم يُرسل رد وسترفض النواة تلقائيًا.";
                _approveBtn.Enabled = false;
                _rejectBtn.Enabled = false;
                return;
            }
            try
            {
                Dictionary<string, object> response = new Dictionary<string, object>();
                response["v"] = 1;
                response["nonce"] = _approvalNonce;
                response["decision"] = approve ? "approve" : "reject";
                // إعادة بصمة الأمر كما وردت: النواة تتحقق منها مع nonce
                response["commandHash"] = _approvalCommandHash;
                response["timeUtc"] = DateTime.UtcNow.ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture);
                AtomicWriteText(Path.Combine(_baseDir, "approval-response.json"), JsonUtil.Create().Serialize(response));
                _approvalDecided = true;
                _approveEnableTimer.Stop();
                _approveBtn.Enabled = false;
                _rejectBtn.Enabled = false;
                AcceptButton = null;
                _approvalCountdown.Text = approve
                    ? "أرسلتَ الموافقة، النواة ستنفذ وتبلغ بالنتيجة."
                    : "أرسلتَ الرفض، لن يُنفذ شيء.";
            }
            catch (Exception ex)
            {
                SetComposerStatus("تعذر كتابة قرار الموافقة: " + ex.Message, true);
            }
        }

        // ---------- سجل النواة ----------

        // فك سطر سجل: UTF-8 صارم أولًا (النواة تكتب UTF8 بلا BOM)،
        // وWindows-1256 احتياطيًا لأسطر قديمة كُتبت بترميز ANSI عربي
        // كانت تظهر مربعات U+FFFD. كل سطر مستقل فلا يفسد سطرٌ آخر.
        private static string DecodeLogLine(byte[] bytes, int offset, int count)
        {
            string text;
            try
            {
                text = new UTF8Encoding(false, true).GetString(bytes, offset, count);
            }
            catch (DecoderFallbackException)
            {
                text = Encoding.GetEncoding(1256).GetString(bytes, offset, count);
            }
            return text.TrimEnd('\r').TrimStart('\uFEFF');
        }

        // [2026-12-29T19:41:05Z] [INFO] رسالة -> 19:41 · رسالة (محلي)
        private static string FormatLogLine(string line)
        {
            if (line.Length < 24 || line[0] != '[') return line;
            int close = line.IndexOf("] [", StringComparison.Ordinal);
            if (close < 0) return line;
            int levelEnd = line.IndexOf(']', close + 3);
            if (levelEnd < 0) return line;
            string stamp = line.Substring(1, close - 1);
            string level = line.Substring(close + 3, levelEnd - close - 3);
            string message = line.Substring(levelEnd + 1).TrimStart();
            DateTime when;
            string time = stamp;
            if (DateTime.TryParse(stamp, CultureInfo.InvariantCulture,
                DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out when))
            {
                string local = FormatLocal(when, "HH:mm");
                if (local != "—") time = local;
            }
            string levelText = level == "ERROR" ? "خطأ" : level == "WARN" ? "تحذير" : "";
            // تبويب فاصل: الوقت مقطع LTR مستقل عند الرسم، لا سلسلة bidi واحدة
            return time + "\t" + (levelText.Length > 0 ? levelText + ": " : "") + message;
        }

        // عزل مقاطع لاتينية/رقمية داخل رسالة عربية بعلامتي LRM حتى لا
        // يعيد bidi ترتيب مسار/أمر أو يقطعه عند طرف السطر
        private static string IsolateLtrRuns(string text)
        {
            return Regex.Replace(text,
                "[A-Za-z0-9][A-Za-z0-9_./\\\\:#\\[\\]\\-]*",
                "\u200E$0\u200E");
        }

        private void DrawLogItem(object sender, DrawItemEventArgs e)
        {
            if (e.Index < 0 || e.Index >= _logList.Items.Count) return;
            Graphics g = e.Graphics;
            MaterialDraw.Prepare(g);
            // المحدد مرئي: تعبئة نغمية من التوكنات بدل سطح البطاقة
            bool selected = (e.State & DrawItemState.Selected) != 0;
            using (SolidBrush bg = new SolidBrush(selected ? Tokens.Tonal : Tokens.Surface))
                g.FillRectangle(bg, e.Bounds);
            string raw = Convert.ToString(_logList.Items[e.Index]);
            string time = "";
            string message = raw;
            int tab = raw.IndexOf('\t');
            if (tab >= 0)
            {
                time = raw.Substring(0, tab);
                message = raw.Substring(tab + 1);
            }
            int pad = Ui.S(6);
            // أيقونة حالة صغيرة (نقطة ملونة من التوكنات) أقصى اليمين:
            // نجاح أخضر، موافقة/تحذير كهرماني، فشل أحمر، غيرها أساسي
            Color dotColor = Tokens.Primary;
            if (message.IndexOf("نجاح") >= 0 || message.IndexOf("اكتمل") >= 0)
                dotColor = Tokens.Success;
            else if (message.IndexOf("موافقة") >= 0 || message.IndexOf("تحذير") >= 0)
                dotColor = Tokens.WarningText;
            else if (message.IndexOf("فشل") >= 0 || message.IndexOf("خطأ") >= 0)
                dotColor = Tokens.Danger;
            int dotD = Ui.S(7);
            using (SolidBrush dotBrush = new SolidBrush(dotColor))
                g.FillEllipse(dotBrush, e.Bounds.Right - pad - dotD,
                    e.Bounds.Y + (e.Bounds.Height - dotD) / 2, dotD, dotD);
            int timeWidth = 0;
            if (time.Length > 0)
            {
                // وقت جدولي (Consolas) معزول LTR في جهة البدء يمينًا
                Font timeFont = FontCache.Get("Consolas", 8.5f, false);
                timeWidth = TextRenderer.MeasureText(time, timeFont).Width;
                TextRenderer.DrawText(g, "\u200E" + time + "\u200E", timeFont,
                    new Rectangle(e.Bounds.Right - pad - dotD - Ui.S(6) - timeWidth, e.Bounds.Y,
                        timeWidth, e.Bounds.Height),
                    Tokens.SecondaryText,
                    TextFormatFlags.Left | TextFormatFlags.VerticalCenter |
                    TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding);
                timeWidth += Ui.S(8) + dotD + Ui.S(6);
            }
            int messageWidth = e.Bounds.Width - pad * 2 - timeWidth;
            if (messageWidth < 40) messageWidth = 40;
            // رسالة عربية: نقاط الحذف عند طرفها المنطقي الأخير (يسارًا
            // بصريًا) لا قصّ صامت، والنص الكامل في تلميح عند الوقوف
            TextRenderer.DrawText(g, IsolateLtrRuns(message), _logList.Font,
                new Rectangle(e.Bounds.X + pad, e.Bounds.Y,
                    messageWidth, e.Bounds.Height),
                Tokens.Text,
                TextFormatFlags.RightToLeft | TextFormatFlags.Right |
                TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis |
                TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding);
        }

        private void OnLogMouseMove(object sender, MouseEventArgs e)
        {
            if (_logTip == null) return;
            int index = _logList.IndexFromPoint(e.Location);
            if (index == _logTipIndex) return;
            _logTipIndex = index;
            if (index < 0 || index >= _logList.Items.Count)
            {
                _logTip.SetToolTip(_logList, null);
                return;
            }
            string raw = Convert.ToString(_logList.Items[index]);
            // تلميح ملفوف عند ~90 حرفًا على حدود الكلمات: سطر سجل
            // طويل بلا لفّ كان يعرض تلميحًا بعرض الشاشة تقريبًا
            string tip = raw.Replace("\t", " · ");
            StringBuilder wrapped = new StringBuilder(tip.Length + 16);
            int lineStart = 0;
            while (tip.Length - lineStart > 90)
            {
                int cut = tip.LastIndexOf(' ', lineStart + 90, 90);
                if (cut <= lineStart) cut = lineStart + 90;
                wrapped.Append(tip.Substring(lineStart, cut - lineStart));
                wrapped.Append("\r\n");
                lineStart = cut;
                while (lineStart < tip.Length && tip[lineStart] == ' ') lineStart++;
            }
            wrapped.Append(tip.Substring(lineStart));
            _logTip.SetToolTip(_logList, wrapped.ToString());
        }

        private void RefreshLogTail()
        {
            try
            {
                string logPath = Path.Combine(_baseDir, "danchannel.log");
                if (!File.Exists(logPath)) return;
                byte[] bytes;
                long startAt;
                using (FileStream stream = new FileStream(logPath, FileMode.Open, FileAccess.Read,
                    FileShare.ReadWrite | FileShare.Delete))
                {
                    // آخر 64KB فقط بـ Seek، لا قراءة السجل كله كل 5 ثوانٍ
                    startAt = stream.Length - 65536;
                    if (startAt < 0) startAt = 0;
                    stream.Seek(startAt, SeekOrigin.Begin);
                    bytes = new byte[stream.Length - startAt];
                    int read = 0;
                    while (read < bytes.Length)
                    {
                        int n = stream.Read(bytes, read, bytes.Length - read);
                        if (n <= 0) break;
                        read += n;
                    }
                    if (read < bytes.Length) Array.Resize(ref bytes, read);
                }
                int pos = 0;
                if (startAt > 0)
                {
                    // تخطي أول سطر مقصوص من المنتصف
                    while (pos < bytes.Length && bytes[pos] != (byte)'\n') pos++;
                    if (pos < bytes.Length) pos++;
                }
                List<string> display = new List<string>();
                while (pos < bytes.Length)
                {
                    int lineStart = pos;
                    while (pos < bytes.Length && bytes[pos] != (byte)'\n') pos++;
                    string line = DecodeLogLine(bytes, lineStart, pos - lineStart);
                    if (pos < bytes.Length) pos++;
                    if (line.Trim().Length == 0) continue;
                    display.Add(FormatLogLine(line));
                }
                // آخر أحداث بقدر ارتفاع البطاقة فعلًا (مكبّرًا تمتلئ،
                // لا فراغ أسفلها) بسقف 12: لا شريط تمرير جانبي،
                // وذيل السجل يبقى مقروءًا (الأحدث في الأسفل)
                int itemH = _logList.ItemHeight;
                if (itemH < 10) itemH = 16;
                int fit = _logList.Height > 0 ? _logList.Height / itemH : 6;
                if (fit < 1) fit = 1; // لا رفع قسري: كان يقصّ أسطرًا كاملة
                if (fit > 12) fit = 12;
                string key = string.Join("\n", display.ToArray()) + "|" + fit;
                if (key == _lastLogText) return;
                _lastLogText = key;
                _logList.BeginUpdate();
                try
                {
                    _logList.Items.Clear();
                    int start = Math.Max(0, display.Count - fit);
                    for (int i = start; i < display.Count; i++) _logList.Items.Add(display[i]);
                }
                finally
                {
                    _logList.EndUpdate();
                }
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine(ex.Message);
            }
        }
    }
}
