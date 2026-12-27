using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.Drawing.Printing;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Text;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows.Forms;
using System.Xml.Linq;
using Windows.Foundation;
using Windows.Globalization;
using Windows.Graphics.Imaging;
using Windows.Media.Ocr;
using Windows.Storage.Streams;

namespace M428Tool
{
    public class SettingsData
    {
        public string PrinterIp { get; set; }
        public string SaveDir { get; set; }
        public string Format { get; set; }
        public string Source { get; set; }
        public string Color { get; set; }
        public int Dpi { get; set; }
        public string PrinterName { get; set; }
        public string OcrLanguage { get; set; }
    }

    internal static class Config
    {
        private static string[] Candidates()
        {
            return new string[]
            {
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "M428Tool", "config.json"),
                Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "config.json"),
                Path.Combine(Path.GetTempPath(), "M428Tool", "config.json")
            };
        }

        public static SettingsData Load()
        {
            SettingsData s = new SettingsData
            {
                PrinterIp = "192.168.10.197",
                SaveDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "Сканы"),
                Format = "pdf",
                Source = "auto",
                Color = "RGB24",
                Dpi = 300,
                PrinterName = "",
                OcrLanguage = "ru"
            };
            foreach (string path in Candidates())
            {
                try
                {
                    if (!File.Exists(path)) continue;
                    SettingsData saved = new JavaScriptSerializer().Deserialize<SettingsData>(File.ReadAllText(path, Encoding.UTF8));
                    if (saved != null)
                    {
                        if (!string.IsNullOrEmpty(saved.PrinterIp)) s.PrinterIp = saved.PrinterIp;
                        if (!string.IsNullOrEmpty(saved.SaveDir)) s.SaveDir = saved.SaveDir;
                        if (!string.IsNullOrEmpty(saved.Format)) s.Format = saved.Format;
                        if (!string.IsNullOrEmpty(saved.Source)) s.Source = saved.Source;
                        if (!string.IsNullOrEmpty(saved.Color)) s.Color = saved.Color;
                        if (saved.Dpi > 0) s.Dpi = saved.Dpi;
                        if (saved.PrinterName != null) s.PrinterName = saved.PrinterName;
                        if (saved.OcrLanguage != null) s.OcrLanguage = saved.OcrLanguage;
                    }
                    break;
                }
                catch { }
            }
            return s;
        }

        public static void Save(SettingsData s)
        {
            string json = new JavaScriptSerializer().Serialize(s);
            foreach (string path in Candidates())
            {
                try
                {
                    string dir = Path.GetDirectoryName(path);
                    if (!Directory.Exists(dir)) Directory.CreateDirectory(dir);
                    File.WriteAllText(path, json, new UTF8Encoding(false));
                    return;
                }
                catch { }
            }
        }
    }

    internal static class Escl
    {
        public static string GetText(string ip, string path, int timeoutMs)
        {
            HttpWebRequest req = (HttpWebRequest)WebRequest.Create("http://" + ip + path);
            req.Timeout = timeoutMs;
            req.ReadWriteTimeout = timeoutMs;
            using (HttpWebResponse resp = (HttpWebResponse)req.GetResponse())
            using (StreamReader sr = new StreamReader(resp.GetResponseStream(), Encoding.UTF8))
                return sr.ReadToEnd();
        }

        public static string GetStatus(string ip)
        {
            return GetText(ip, "/eSCL/ScannerStatus", 8000);
        }

        public static string GetCapabilities(string ip)
        {
            return GetText(ip, "/eSCL/ScannerCapabilities", 8000);
        }

        public static string GetXml(string ip, string path)
        {
            return GetText(ip, path, 6000);
        }

        public static List<byte[]> Scan(string ip, string source, string colorMode, int dpi, out bool usedAdf)
        {
            string status = "";
            try { status = GetStatus(ip); } catch { }
            bool adfLoaded = status.Contains("<scan:AdfState>ScannerAdfLoaded");
            usedAdf = (source == "adf") || (source == "auto" && adfLoaded);
            string input = usedAdf ? "Feeder" : "Platen";

            string settings = "<?xml version=\"1.0\" encoding=\"UTF-8\"?>\n" +
                "<scan:ScanSettings xmlns:scan=\"http://schemas.hp.com/imaging/escl/2011/05/03\" xmlns:pwg=\"http://www.pwg.org/schemas/2010/12/sm\">\n" +
                "<pwg:Version>2.63</pwg:Version>\n" +
                "<scan:Intent>Document</scan:Intent>\n" +
                "<pwg:InputSource>" + input + "</pwg:InputSource>\n" +
                "<pwg:DocumentFormat>image/jpeg</pwg:DocumentFormat>\n" +
                "<scan:ColorMode>" + colorMode + "</scan:ColorMode>\n" +
                "<pwg:Resolution><pwg:XResolution>" + dpi + "</pwg:XResolution><pwg:YResolution>" + dpi + "</pwg:YResolution></pwg:Resolution>\n" +
                "</scan:ScanSettings>";

            byte[] body = Encoding.UTF8.GetBytes(settings);
            HttpWebRequest req = (HttpWebRequest)WebRequest.Create("http://" + ip + "/eSCL/ScanJobs");
            req.Method = "POST";
            req.ContentType = "application/xml";
            req.ContentLength = body.Length;
            req.Timeout = 30000;
            req.ReadWriteTimeout = 30000;
            using (Stream s = req.GetRequestStream()) s.Write(body, 0, body.Length);

            string jobUrl;
            using (HttpWebResponse resp = (HttpWebResponse)req.GetResponse())
                jobUrl = resp.Headers["Location"];
            if (string.IsNullOrEmpty(jobUrl)) throw new Exception("Принтер не вернул задание сканирования");

            List<byte[]> images = new List<byte[]>();
            try
            {
                int maxPages = usedAdf ? 100 : 1;
                for (int i = 0; i < maxPages; i++)
                {
                    try
                    {
                        HttpWebRequest get = (HttpWebRequest)WebRequest.Create(jobUrl + "/NextDocument");
                        get.Timeout = 60000;
                        get.ReadWriteTimeout = 60000;
                        using (HttpWebResponse resp = (HttpWebResponse)get.GetResponse())
                        using (MemoryStream ms = new MemoryStream())
                        {
                            using (Stream rs = resp.GetResponseStream()) rs.CopyTo(ms);
                            images.Add(ms.ToArray());
                        }
                    }
                    catch (WebException we)
                    {
                        HttpWebResponse resp = we.Response as HttpWebResponse;
                        if (resp != null && resp.StatusCode == HttpStatusCode.NotFound) break;
                        throw;
                    }
                    if (!usedAdf) break;
                }
            }
            finally
            {
                try
                {
                    HttpWebRequest del = (HttpWebRequest)WebRequest.Create(jobUrl);
                    del.Method = "DELETE";
                    del.Timeout = 5000;
                    using (HttpWebResponse r = (HttpWebResponse)del.GetResponse()) { }
                }
                catch { }
            }
            if (images.Count == 0) throw new Exception("Документ не получен. Проверьте, заложен ли лист.");
            return images;
        }

        public static List<string> FindPrinters()
        {
            List<string> found = new List<string>();
            string baseIp = "";
            try
            {
                IPAddress[] local = Dns.GetHostAddresses(Dns.GetHostName());
                foreach (IPAddress a in local)
                {
                    string s = a.ToString();
                    if (s.StartsWith("192.168.") || s.StartsWith("10."))
                    {
                        string[] parts = s.Split('.');
                        baseIp = parts[0] + "." + parts[1] + "." + parts[2] + ".";
                        break;
                    }
                }
            }
            catch { }
            if (string.IsNullOrEmpty(baseIp)) return found;

            object lockObj = new object();
            System.Threading.Tasks.Parallel.For(1, 255, new ParallelOptions { MaxDegreeOfParallelism = 24 }, i =>
            {
                string ip = baseIp + i;
                try
                {
                    string cap = GetText(ip, "/eSCL/ScannerCapabilities", 1200);
                    if (cap.Contains("M428") || cap.Contains("LaserJet"))
                    {
                        lock (lockObj) if (!found.Contains(ip)) found.Add(ip);
                    }
                }
                catch { }
            });
            return found;
        }
    }

    internal static class PdfWriter
    {
        private static void JpegInfo(byte[] b, out int width, out int height, out int components)
        {
            width = 1; height = 1; components = 3;
            int i = 2;
            while (i + 9 < b.Length)
            {
                if (b[i] != 0xFF) { i++; continue; }
                byte marker = b[i + 1];
                if (marker == 0xD8 || marker == 0xD9 || (marker >= 0xD0 && marker <= 0xD7)) { i += 2; continue; }
                int len = (b[i + 2] << 8) | b[i + 3];
                if (len < 2) break;
                if (marker == 0xC0 || marker == 0xC1 || marker == 0xC2 || marker == 0xC3)
                {
                    height = (b[i + 5] << 8) | b[i + 6];
                    width = (b[i + 7] << 8) | b[i + 8];
                    components = b[i + 9];
                    return;
                }
                i += 2 + len;
            }
        }

        public static void SaveJpegs(List<byte[]> jpegs, string path)
        {
            const double pageW = 595.28;
            const double pageH = 841.89;
            const double margin = 20.0;

            List<byte[]> objects = new List<byte[]>();
            objects.Add(null); // 1: Catalog
            objects.Add(null); // 2: Pages

            List<int> pageIds = new List<int>();
            foreach (byte[] jpg in jpegs)
            {
                int w, h, comps;
                JpegInfo(jpg, out w, out h, out comps);
                double scale = Math.Min((pageW - 2 * margin) / w, (pageH - 2 * margin) / h);
                double dw = w * scale, dh = h * scale;
                double x = (pageW - dw) / 2.0, y = (pageH - dh) / 2.0;

                int pageId = objects.Count + 1; objects.Add(null);
                int contentId = objects.Count + 1; objects.Add(null);
                int imageId = objects.Count + 1; objects.Add(null);
                pageIds.Add(pageId);

                string content = string.Format(CultureInfo.InvariantCulture,
                    "q {0:F2} 0 0 {1:F2} {2:F2} {3:F2} cm /Im0 Do Q", dw, dh, x, y);
                byte[] contentBytes = Encoding.ASCII.GetBytes(content);

                objects[pageId - 1] = Encoding.ASCII.GetBytes(string.Format(CultureInfo.InvariantCulture,
                    "<< /Type /Page /Parent 2 0 R /MediaBox [0 0 {0:F2} {1:F2}] " +
                    "/Resources << /XObject << /Im0 {2} 0 R >> >> /Contents {3} 0 R >>",
                    pageW, pageH, imageId, contentId));

                MemoryStream cs = new MemoryStream();
                byte[] hdr = Encoding.ASCII.GetBytes("<< /Length " + contentBytes.Length + " >>\nstream\n");
                cs.Write(hdr, 0, hdr.Length);
                cs.Write(contentBytes, 0, contentBytes.Length);
                byte[] end = Encoding.ASCII.GetBytes("\nendstream");
                cs.Write(end, 0, end.Length);
                objects[contentId - 1] = cs.ToArray();

                string csName = comps == 1 ? "/DeviceGray" : "/DeviceRGB";
                MemoryStream img = new MemoryStream();
                byte[] ih = Encoding.ASCII.GetBytes(string.Format(CultureInfo.InvariantCulture,
                    "<< /Type /XObject /Subtype /Image /Width {0} /Height {1} /ColorSpace {2} " +
                    "/BitsPerComponent 8 /Filter /DCTDecode /Length {3} >>\nstream\n",
                    w, h, csName, jpg.Length));
                img.Write(ih, 0, ih.Length);
                img.Write(jpg, 0, jpg.Length);
                byte[] iend = Encoding.ASCII.GetBytes("\nendstream");
                img.Write(iend, 0, iend.Length);
                objects[imageId - 1] = img.ToArray();
            }

            string kids = string.Join(" ", pageIds.Select(id => id + " 0 R").ToArray());
            objects[0] = Encoding.ASCII.GetBytes("<< /Type /Catalog /Pages 2 0 R >>");
            objects[1] = Encoding.ASCII.GetBytes("<< /Type /Pages /Kids [" + kids + "] /Count " + pageIds.Count + " >>");

            using (MemoryStream pdf = new MemoryStream())
            {
                byte[] header = new byte[] { 0x25, 0x50, 0x44, 0x46, 0x2D, 0x31, 0x2E, 0x34, 0x0A, 0x25, 0xE2, 0xE3, 0xCF, 0xD3, 0x0A };
                pdf.Write(header, 0, header.Length);
                long[] offsets = new long[objects.Count + 1];
                for (int i = 0; i < objects.Count; i++)
                {
                    offsets[i + 1] = pdf.Position;
                    byte[] num = Encoding.ASCII.GetBytes((i + 1) + " 0 obj\n");
                    pdf.Write(num, 0, num.Length);
                    pdf.Write(objects[i], 0, objects[i].Length);
                    byte[] tail = Encoding.ASCII.GetBytes("\nendobj\n");
                    pdf.Write(tail, 0, tail.Length);
                }
                long xrefPos = pdf.Position;
                byte[] xrefHead = Encoding.ASCII.GetBytes("xref\n0 " + (objects.Count + 1) + "\n0000000000 65535 f \n");
                pdf.Write(xrefHead, 0, xrefHead.Length);
                for (int i = 1; i <= objects.Count; i++)
                {
                    byte[] line = Encoding.ASCII.GetBytes(string.Format(CultureInfo.InvariantCulture, "{0:D10} 00000 n \n", offsets[i]));
                    pdf.Write(line, 0, line.Length);
                }
                byte[] trailer = Encoding.ASCII.GetBytes(
                    "trailer\n<< /Size " + (objects.Count + 1) + " /Root 1 0 R >>\nstartxref\n" + xrefPos + "\n%%EOF\n");
                pdf.Write(trailer, 0, trailer.Length);
                File.WriteAllBytes(path, pdf.ToArray());
            }
        }
    }

    internal static class IppPrint
    {
        private static void AddAttr(Stream s, byte tag, string name, string value)
        {
            byte[] nb = Encoding.UTF8.GetBytes(name);
            byte[] vb = Encoding.UTF8.GetBytes(value);
            s.WriteByte(tag);
            s.WriteByte((byte)(nb.Length >> 8));
            s.WriteByte((byte)(nb.Length & 0xFF));
            s.Write(nb, 0, nb.Length);
            s.WriteByte((byte)(vb.Length >> 8));
            s.WriteByte((byte)(vb.Length & 0xFF));
            s.Write(vb, 0, vb.Length);
        }

        public static void Send(string ip, byte[] document, string mime)
        {
            string uri = "http://" + ip + ":631/ipp/print";
            using (MemoryStream ms = new MemoryStream())
            {
                ms.Write(new byte[] { 0x01, 0x01, 0x00, 0x02, 0x00, 0x00, 0x00, 0x01 }, 0, 8);
                AddAttr(ms, 0x47, "attributes-charset", "utf-8");
                AddAttr(ms, 0x48, "attributes-natural-language", "en");
                AddAttr(ms, 0x45, "printer-uri", uri);
                AddAttr(ms, 0x49, "document-format", mime);
                ms.WriteByte(0x03);
                ms.Write(document, 0, document.Length);

                byte[] body = ms.ToArray();
                HttpWebRequest req = (HttpWebRequest)WebRequest.Create(uri);
                req.Method = "POST";
                req.ContentType = "application/ipp";
                req.ContentLength = body.Length;
                req.Timeout = 60000;
                req.ReadWriteTimeout = 60000;
                using (Stream rs = req.GetRequestStream()) rs.Write(body, 0, body.Length);
                using (HttpWebResponse resp = (HttpWebResponse)req.GetResponse())
                using (Stream rs = resp.GetResponseStream())
                {
                    byte[] hdr = new byte[8];
                    int read = 0;
                    while (read < 8)
                    {
                        int n = rs.Read(hdr, read, 8 - read);
                        if (n <= 0) break;
                        read += n;
                    }
                    if (read < 8) throw new Exception("Принтер вернул некорректный IPP-ответ");
                    int code = (hdr[4] << 8) | hdr[5];
                    if (code != 0) throw new Exception("IPP-ошибка принтера: 0x" + code.ToString("X4"));
                }
            }
        }
    }

    internal static class OcrHelper
    {
        private static T WaitOp<T>(IAsyncOperation<T> op)
        {
            while (op.Status == AsyncStatus.Started) System.Threading.Thread.Sleep(20);
            if (op.Status != AsyncStatus.Completed) throw new Exception("Операция Windows OCR не выполнена: " + op.Status);
            return op.GetResults();
        }

        public static string Recognize(byte[] jpeg, string lang)
        {
            return Task.Run(() =>
            {
                using (InMemoryRandomAccessStream input = new InMemoryRandomAccessStream())
                {
                    DataWriter writer = new DataWriter(input);
                    writer.WriteBytes(jpeg);
                    WaitOp<uint>(writer.StoreAsync());
                    WaitOp<bool>(writer.FlushAsync());
                    writer.DetachStream();
                    input.Seek(0);
                    BitmapDecoder decoder = WaitOp<BitmapDecoder>(BitmapDecoder.CreateAsync(input));
                    SoftwareBitmap bmp = WaitOp<SoftwareBitmap>(decoder.GetSoftwareBitmapAsync(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Ignore));
                    OcrEngine engine = null;
                    if (!string.IsNullOrEmpty(lang))
                    {
                        try { engine = OcrEngine.TryCreateFromLanguage(new Language(lang)); } catch { }
                    }
                    if (engine == null)
                    {
                        try { engine = OcrEngine.TryCreateFromUserProfileLanguages(); } catch { }
                    }
                    if (engine == null) throw new Exception("В Windows не установлен языковой пакет распознавания текста.");
                    OcrResult result = WaitOp<OcrResult>(engine.RecognizeAsync(bmp));
                    return result.Text;
                }
            }).GetAwaiter().GetResult();
        }

        public static List<string> AvailableLanguages()
        {
            List<string> list = new List<string>();
            try
            {
                foreach (Language l in OcrEngine.AvailableRecognizerLanguages) list.Add(l.LanguageTag);
            }
            catch { }
            return list;
        }
    }

    public class MainForm : Form
    {
        private SettingsData cfg;
        private TabControl tabs;
        private TextBox txtIp;
        private Label lblConn;

        private ComboBox cmbSource, cmbFormat, cmbColor, cmbDpi, cmbOcrLang, cmbPrinters;
        private PictureBox preview;
        private Label lblPage, lblScanStatus;
        private Button btnScan, btnSave, btnOpenFolder, btnOcr, btnOcrScanSave, btnPrint;
        private RadioButton rdoIpp, rdoWindows;
        private RichTextBox rtbOcr;
        private TextBox txtFilePath;
        private RichTextBox rtbStatus;
        private TextBox txtSaveDir, txtScanDir;
        private Button btnBrowseDir, btnFindPrinter, btnSaveSettings;
        private Button btnSaveQuick, btnBrowseScanDir;

        private List<byte[]> pages = new List<byte[]>();
        private int currentPage = 0;

        public MainForm()
        {
            cfg = Config.Load();
            Text = "M428 Tool — HP LaserJet Pro MFP M428dw";
            Width = 980; Height = 760;
            MinimumSize = new System.Drawing.Size(780, 620);
            StartPosition = FormStartPosition.CenterScreen;
            BackColor = SystemColors.Control;

            Panel top = new Panel { Dock = DockStyle.Top, Height = 48, BackColor = Color.FromArgb(45, 55, 70) };
            top.Controls.Add(new Label { Text = "Принтер IP:", ForeColor = Color.White, Left = 12, Top = 13, AutoSize = true, Font = new Font("Segoe UI", 9F, FontStyle.Bold) });
            txtIp = new TextBox { Text = cfg.PrinterIp, Left = 82, Top = 10, Width = 130, Font = new Font("Segoe UI", 9F) };
            top.Controls.Add(txtIp);
            Button btnCheck = new Button { Text = "Проверить", Left = 220, Top = 9, Width = 90, Height = 28, FlatStyle = FlatStyle.Flat };
            btnCheck.FlatAppearance.BorderColor = Color.FromArgb(100, 115, 135);
            btnCheck.Click += delegate { CheckConnection(); };
            top.Controls.Add(btnCheck);
            lblConn = new Label { Text = "…", ForeColor = Color.Silver, Left = 325, Top = 14, AutoSize = true, Font = new Font("Segoe UI", 9F) };
            top.Controls.Add(lblConn);
            Controls.Add(top);

            tabs = new TabControl { Dock = DockStyle.Fill, Font = new Font("Segoe UI", 9F) };
            tabs.TabPages.Add(BuildScanTab());
            tabs.TabPages.Add(BuildOcrTab());
            tabs.TabPages.Add(BuildPrintTab());
            tabs.TabPages.Add(BuildStatusTab());
            tabs.TabPages.Add(BuildSettingsTab());
            Controls.Add(tabs);

            Shown += delegate { CheckConnection(); };
        }

        private static Label MakeLabel(string text, int x, int y, int w)
        {
            return new Label { Text = text, Left = x, Top = y, Width = w, AutoEllipsis = true };
        }

        private TabPage BuildScanTab()
        {
            TabPage p = new TabPage("Сканирование");

            GroupBox g = new GroupBox { Text = "Параметры сканирования", Left = 12, Top = 10, Width = 940, Height = 72 };
            g.Controls.Add(MakeLabel("Источник", 12, 24, 70));
            cmbSource = new ComboBox { Left = 85, Top = 21, Width = 120, DropDownStyle = ComboBoxStyle.DropDownList };
            cmbSource.Items.AddRange(new object[] { "Авто (УАПД/стекло)", "УАПД", "Стекло" });
            cmbSource.SelectedIndex = cfg.Source == "adf" ? 1 : (cfg.Source == "platen" ? 2 : 0);
            g.Controls.Add(cmbSource);

            g.Controls.Add(MakeLabel("Формат", 225, 24, 55));
            cmbFormat = new ComboBox { Left = 285, Top = 21, Width = 95, DropDownStyle = ComboBoxStyle.DropDownList };
            cmbFormat.Items.AddRange(new object[] { "PDF", "JPEG" });
            cmbFormat.SelectedIndex = cfg.Format == "jpg" ? 1 : 0;
            g.Controls.Add(cmbFormat);

            g.Controls.Add(MakeLabel("Цвет", 400, 24, 45));
            cmbColor = new ComboBox { Left = 450, Top = 21, Width = 130, DropDownStyle = ComboBoxStyle.DropDownList };
            cmbColor.Items.AddRange(new object[] { "Цветной", "Оттенки серого", "Чёрно-белый" });
            cmbColor.SelectedIndex = cfg.Color == "Grayscale8" ? 1 : (cfg.Color == "BlackAndWhite1" ? 2 : 0);
            g.Controls.Add(cmbColor);

            g.Controls.Add(MakeLabel("Разрешение", 605, 24, 85));
            cmbDpi = new ComboBox { Left = 695, Top = 21, Width = 90, DropDownStyle = ComboBoxStyle.DropDownList };
            cmbDpi.Items.AddRange(new object[] { "150", "200", "300", "600" });
            int di = cmbDpi.Items.IndexOf(cfg.Dpi.ToString(CultureInfo.InvariantCulture));
            cmbDpi.SelectedIndex = di >= 0 ? di : 2;
            g.Controls.Add(cmbDpi);
            p.Controls.Add(g);

            btnScan = new Button { Text = "Сканировать", Left = 12, Top = 92, Width = 150, Height = 36, Font = new Font("Segoe UI", 9F, FontStyle.Bold) };
            btnScan.Click += delegate { DoScan(); };
            p.Controls.Add(btnScan);

            btnSaveQuick = new Button { Text = "Сохранить в папку", Left = 172, Top = 92, Width = 155, Height = 36, Enabled = false };
            btnSaveQuick.Click += delegate { SaveQuick(); };
            p.Controls.Add(btnSaveQuick);

            btnSave = new Button { Text = "Сохранить как...", Left = 337, Top = 92, Width = 130, Height = 36, Enabled = false };
            btnSave.Click += delegate { SaveCurrent(); };
            p.Controls.Add(btnSave);

            btnOpenFolder = new Button { Text = "Открыть папку", Left = 477, Top = 92, Width = 120, Height = 36 };
            btnOpenFolder.Click += delegate { OpenFolder(cfg.SaveDir); };
            p.Controls.Add(btnOpenFolder);

            lblScanStatus = new Label { Text = "Готово к сканированию", Left = 610, Top = 102, Width = 340, AutoEllipsis = true };
            p.Controls.Add(lblScanStatus);

            p.Controls.Add(MakeLabel("Папка сохранения:", 12, 144, 120));
            txtScanDir = new TextBox { Text = cfg.SaveDir, Left = 135, Top = 140, Width = 720 };
            txtScanDir.TextChanged += delegate
            {
                string d = txtScanDir.Text.Trim();
                if (d.Length > 2 && Directory.Exists(d)) SetSaveDir(d);
            };
            txtScanDir.Leave += delegate
            {
                string d = txtScanDir.Text.Trim();
                if (string.IsNullOrEmpty(d)) { txtScanDir.Text = cfg.SaveDir; return; }
                try
                {
                    if (!Directory.Exists(d)) Directory.CreateDirectory(d);
                    SetSaveDir(d);
                }
                catch { txtScanDir.Text = cfg.SaveDir; }
            };
            p.Controls.Add(txtScanDir);
            btnBrowseScanDir = new Button { Text = "Обзор...", Left = 865, Top = 139, Width = 85, Height = 26 };
            btnBrowseScanDir.Click += delegate
            {
                FolderBrowserDialog d = new FolderBrowserDialog { SelectedPath = cfg.SaveDir };
                if (d.ShowDialog() == DialogResult.OK) SetSaveDir(d.SelectedPath);
            };
            p.Controls.Add(btnBrowseScanDir);

            Panel view = new Panel { Left = 12, Top = 176, Width = 940, Height = 490, BackColor = Color.FromArgb(235, 238, 242), BorderStyle = BorderStyle.FixedSingle };
            preview = new PictureBox { Dock = DockStyle.Fill, SizeMode = PictureBoxSizeMode.Zoom, BackColor = Color.FromArgb(235, 238, 242) };
            view.Controls.Add(preview);
            p.Controls.Add(view);

            Panel nav = new Panel { Left = 12, Top = 670, Width = 940, Height = 30 };
            Button prev = new Button { Text = "◀", Width = 34, Height = 26, Left = 0 };
            prev.Click += delegate { ShowPage(currentPage - 1); };
            Button next = new Button { Text = "▶", Width = 34, Height = 26, Left = 38 };
            next.Click += delegate { ShowPage(currentPage + 1); };
            lblPage = new Label { Text = "Нет страниц", Left = 82, Top = 5, Width = 250, AutoSize = true };
            nav.Controls.AddRange(new Control[] { prev, next, lblPage });
            p.Controls.Add(nav);
            return p;
        }

        private TabPage BuildOcrTab()
        {
            TabPage p = new TabPage("OCR (текст)");
            p.Controls.Add(MakeLabel("Язык распознавания:", 14, 14, 140));
            cmbOcrLang = new ComboBox { Left = 155, Top = 11, Width = 160, DropDownStyle = ComboBoxStyle.DropDownList };
            foreach (string l in OcrHelper.AvailableLanguages()) cmbOcrLang.Items.Add(l);
            if (cmbOcrLang.Items.Count == 0) { cmbOcrLang.Items.Add("ru"); cmbOcrLang.Items.Add("en-US"); }
            int li = cmbOcrLang.Items.IndexOf(cfg.OcrLanguage);
            cmbOcrLang.SelectedIndex = li >= 0 ? li : 0;
            p.Controls.Add(cmbOcrLang);

            btnOcr = new Button { Text = "Распознать текущую страницу", Left = 335, Top = 10, Width = 215, Height = 30, Enabled = false };
            btnOcr.Click += delegate { DoOcr(false); };
            p.Controls.Add(btnOcr);

            btnOcrScanSave = new Button { Text = "Сканировать и распознать", Left = 560, Top = 10, Width = 205, Height = 30 };
            btnOcrScanSave.Click += delegate { DoOcr(true); };
            p.Controls.Add(btnOcrScanSave);

            Button btnCopy = new Button { Text = "Копировать", Left = 780, Top = 10, Width = 85, Height = 30 };
            btnCopy.Click += delegate { if (!string.IsNullOrEmpty(rtbOcr.Text)) Clipboard.SetText(rtbOcr.Text); };
            p.Controls.Add(btnCopy);

            Button btnSaveTxt = new Button { Text = "Сохранить .txt", Left = 870, Top = 10, Width = 95, Height = 30 };
            btnSaveTxt.Click += delegate { SaveOcrText(); };
            p.Controls.Add(btnSaveTxt);

            rtbOcr = new RichTextBox { Left = 12, Top = 52, Width = 940, Height = 595, ReadOnly = true, Font = new Font("Consolas", 10F), ScrollBars = RichTextBoxScrollBars.Both, WordWrap = true };
            p.Controls.Add(rtbOcr);
            return p;
        }

        private TabPage BuildPrintTab()
        {
            TabPage p = new TabPage("Печать");
            p.Controls.Add(MakeLabel("Файл для печати:", 14, 16, 130));
            txtFilePath = new TextBox { Left = 145, Top = 13, Width = 650, ReadOnly = true };
            p.Controls.Add(txtFilePath);

            Button btnChoose = new Button { Text = "Выбрать...", Left = 805, Top = 12, Width = 90, Height = 26 };
            btnChoose.Click += delegate
            {
                OpenFileDialog d = new OpenFileDialog { Filter = "Все файлы (*.*)|*.*" };
                if (d.ShowDialog() == DialogResult.OK) txtFilePath.Text = d.FileName;
            };
            p.Controls.Add(btnChoose);

            p.Controls.Add(MakeLabel("Принтер:", 14, 56, 130));
            cmbPrinters = new ComboBox { Left = 145, Top = 53, Width = 500, DropDownStyle = ComboBoxStyle.DropDownList };
            foreach (string name in PrinterSettings.InstalledPrinters) cmbPrinters.Items.Add(name);
            string target = string.IsNullOrEmpty(cfg.PrinterName) ? "M428dw" : cfg.PrinterName;
            int pi = -1;
            for (int i = 0; i < cmbPrinters.Items.Count; i++)
                if (cmbPrinters.Items[i].ToString().IndexOf(target, StringComparison.OrdinalIgnoreCase) >= 0) { pi = i; break; }
            cmbPrinters.SelectedIndex = pi >= 0 ? pi : 0;
            p.Controls.Add(cmbPrinters);

            rdoIpp = new RadioButton { Text = "Напрямую по IP (IPP, без драйвера Windows)", Left = 145, Top = 92, Width = 380, Checked = true };
            rdoWindows = new RadioButton { Text = "Через драйвер Windows", Left = 535, Top = 92, Width = 240 };
            p.Controls.AddRange(new Control[] { rdoIpp, rdoWindows });

            btnPrint = new Button { Text = "Печать", Left = 145, Top = 128, Width = 140, Height = 34, Font = new Font("Segoe UI", 9F, FontStyle.Bold) };
            btnPrint.Click += delegate { DoPrint(); };
            p.Controls.Add(btnPrint);

            p.Controls.Add(MakeLabel("По IP: PDF, JPEG/PNG/BMP (преобразуются в PDF), TXT — работает на чистом ПК без установленного принтера.", 14, 180, 900));
            p.Controls.Add(MakeLabel("Через Windows: любые документы с ассоциированной программой.", 14, 202, 900));
            return p;
        }

        private TabPage BuildStatusTab()
        {
            TabPage p = new TabPage("Статус принтера");
            Button btnRefresh = new Button { Text = "Обновить", Left = 12, Top = 12, Width = 110, Height = 30 };
            btnRefresh.Click += delegate { LoadStatus(); };
            p.Controls.Add(btnRefresh);

            Button btnEws = new Button { Text = "Веб-интерфейс принтера", Left = 132, Top = 12, Width = 190, Height = 30 };
            btnEws.Click += delegate { OpenUrl("http://" + txtIp.Text.Trim()); };
            p.Controls.Add(btnEws);

            rtbStatus = new RichTextBox { Left = 12, Top = 52, Width = 940, Height = 595, ReadOnly = true, Font = new Font("Consolas", 10F), ScrollBars = RichTextBoxScrollBars.Both };
            p.Controls.Add(rtbStatus);
            return p;
        }

        private TabPage BuildSettingsTab()
        {
            TabPage p = new TabPage("Настройки");
            p.Controls.Add(MakeLabel("IP-адрес принтера", 20, 24, 180));
            TextBox ip = new TextBox { Text = cfg.PrinterIp, Left = 205, Top = 20, Width = 180 };
            p.Controls.Add(ip);

            btnFindPrinter = new Button { Text = "Найти в сети", Left = 400, Top = 19, Width = 130, Height = 26 };
            btnFindPrinter.Click += delegate { FindPrinters(ip); };
            p.Controls.Add(btnFindPrinter);

            p.Controls.Add(MakeLabel("Папка сохранения по умолчанию", 20, 70, 230));
            txtSaveDir = new TextBox { Text = cfg.SaveDir, Left = 260, Top = 66, Width = 600 };
            p.Controls.Add(txtSaveDir);
            btnBrowseDir = new Button { Text = "...", Left = 870, Top = 65, Width = 40, Height = 26 };
            btnBrowseDir.Click += delegate
            {
                FolderBrowserDialog d = new FolderBrowserDialog { SelectedPath = txtSaveDir.Text };
                if (d.ShowDialog() == DialogResult.OK) txtSaveDir.Text = d.SelectedPath;
            };
            p.Controls.Add(btnBrowseDir);

            btnSaveSettings = new Button { Text = "Сохранить настройки", Left = 20, Top = 120, Width = 190, Height = 32 };
            btnSaveSettings.Click += delegate
            {
                cfg.PrinterIp = ip.Text.Trim();
                string dir = txtSaveDir.Text.Trim();
                if (!string.IsNullOrEmpty(dir))
                {
                    try
                    {
                        if (!Directory.Exists(dir)) Directory.CreateDirectory(dir);
                        SetSaveDir(dir);
                    }
                    catch { MessageBox.Show("Папка недоступна: " + dir); return; }
                }
                cfg.PrinterName = cmbPrinters.SelectedItem != null ? cmbPrinters.SelectedItem.ToString() : "";
                cfg.OcrLanguage = cmbOcrLang.SelectedItem != null ? cmbOcrLang.SelectedItem.ToString() : "ru";
                Config.Save(cfg);
                txtIp.Text = cfg.PrinterIp;
                MessageBox.Show("Настройки сохранены.", "M428 Tool");
            };
            p.Controls.Add(btnSaveSettings);

            p.Controls.Add(MakeLabel("Конфигурация хранится в %APPDATA%\\M428Tool\\config.json", 20, 175, 700));
            return p;
        }

        private string Ip { get { return txtIp.Text.Trim(); } }

        private void SetSaveDir(string dir)
        {
            if (string.IsNullOrWhiteSpace(dir)) return;
            cfg.SaveDir = dir.Trim();
            if (txtScanDir != null && txtScanDir.Text != cfg.SaveDir) txtScanDir.Text = cfg.SaveDir;
            if (txtSaveDir != null && txtSaveDir.Text != cfg.SaveDir) txtSaveDir.Text = cfg.SaveDir;
            Config.Save(cfg);
        }

        private void CheckConnection()
        {
            lblConn.Text = "Проверка…";
            Application.DoEvents();
            try
            {
                string cap = Escl.GetCapabilities(Ip);
                string model = XmlValue(cap, "MakeAndModel");
                lblConn.Text = string.IsNullOrEmpty(model) ? "Подключён" : model;
                lblConn.ForeColor = Color.LightGreen;
                cfg.PrinterIp = Ip;
            }
            catch (Exception ex)
            {
                lblConn.Text = "Нет связи: " + ex.Message;
                lblConn.ForeColor = Color.Salmon;
            }
        }

        private static string XmlValue(string xml, string localName, bool last = false)
        {
            try
            {
                XDocument doc = XDocument.Parse(xml);
                XElement el = last
                    ? doc.Descendants().LastOrDefault(e => e.Name.LocalName == localName)
                    : doc.Descendants().FirstOrDefault(e => e.Name.LocalName == localName);
                return el != null ? el.Value.Trim() : "";
            }
            catch { return ""; }
        }

        private void LoadStatus()
        {
            StringBuilder sb = new StringBuilder();
            string ip = Ip;
            try
            {
                string cap = Escl.GetCapabilities(ip);
                sb.AppendLine("Модель:        " + XmlValue(cap, "MakeAndModel"));
                sb.AppendLine("Серийный номер:" + XmlValue(cap, "SerialNumber"));
                sb.AppendLine("Версия eSCL:   " + XmlValue(cap, "Version"));
            }
            catch (Exception ex) { sb.AppendLine("eSCL: ошибка — " + ex.Message); }

            try
            {
                string st = Escl.GetStatus(ip);
                sb.AppendLine();
                sb.AppendLine("Состояние сканера: " + XmlValue(st, "State"));
                sb.AppendLine("УАПД:              " + XmlValue(st, "AdfState"));
            }
            catch (Exception ex) { sb.AppendLine("Статус: ошибка — " + ex.Message); }

            try
            {
                string cons = Escl.GetXml(ip, "/DevMgmt/ConsumableConfigDyn.xml");
                sb.AppendLine();
                sb.AppendLine("Картридж:      " + XmlValue(cons, "ConsumableFamilyName") + " (" + XmlValue(cons, "ProductNumber") + ")");
                sb.AppendLine("Состояние:     " + XmlValue(cons, "ConsumableState"));
                sb.AppendLine("Производитель: " + XmlValue(cons, "Name"));
                sb.AppendLine("Установлен:    " + XmlValue(cons, "Date", true));
            }
            catch { sb.AppendLine(); sb.AppendLine("Сведения о расходниках недоступны (откройте веб-интерфейс принтера)."); }

            sb.AppendLine();
            sb.AppendLine("IP:            " + ip);
            sb.AppendLine("Веб-интерфейс: http://" + ip);
            rtbStatus.Text = sb.ToString();
        }

        private void FindPrinters(TextBox ipBox)
        {
            btnFindPrinter.Enabled = false;
            btnFindPrinter.Text = "Поиск…";
            Application.DoEvents();
            try
            {
                List<string> list = Escl.FindPrinters();
                if (list.Count == 0)
                {
                    MessageBox.Show("Принтеры не найдены. Укажите IP вручную.", "Поиск принтера");
                }
                else
                {
                    ipBox.Text = list[0];
                    txtIp.Text = list[0];
                    MessageBox.Show("Найдено: " + string.Join(", ", list.ToArray()), "Поиск принтера");
                    CheckConnection();
                }
            }
            catch (Exception ex) { MessageBox.Show("Ошибка поиска: " + ex.Message); }
            finally { btnFindPrinter.Enabled = true; btnFindPrinter.Text = "Найти в сети"; }
        }

        private void SetScanBusy(bool busy)
        {
            btnScan.Enabled = !busy;
            btnOcrScanSave.Enabled = !busy;
            btnSaveQuick.Enabled = !busy;
            Cursor = busy ? Cursors.WaitCursor : Cursors.Default;
        }

        private void DoScan()
        {
            SetScanBusy(true);
            lblScanStatus.Text = "Сканирование…";
            Application.DoEvents();
            try
            {
                string source = cmbSource.SelectedIndex == 1 ? "adf" : (cmbSource.SelectedIndex == 2 ? "platen" : "auto");
                string color = cmbColor.SelectedIndex == 1 ? "Grayscale8" : (cmbColor.SelectedIndex == 2 ? "BlackAndWhite1" : "RGB24");
                int dpi = int.Parse(cmbDpi.SelectedItem.ToString(), CultureInfo.InvariantCulture);
                bool usedAdf;
                pages = Escl.Scan(Ip, source, color, dpi, out usedAdf);
                currentPage = 0;
                ShowPage(0);
                btnSave.Enabled = true;
                btnSaveQuick.Enabled = true;
                btnOcr.Enabled = true;
                lblScanStatus.Text = string.Format("Получено страниц: {0} ({1}, {2} dpi)", pages.Count, usedAdf ? "УАПД" : "стекло", dpi);
            }
            catch (Exception ex)
            {
                lblScanStatus.Text = "Ошибка: " + ex.Message;
                MessageBox.Show("Не удалось отсканировать:\n" + ex.Message, "M428 Tool", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
            finally { SetScanBusy(false); }
        }

        private void ShowPage(int index)
        {
            if (pages.Count == 0 || index < 0 || index >= pages.Count) return;
            currentPage = index;
            using (MemoryStream ms = new MemoryStream(pages[index]))
            using (Image img = Image.FromStream(ms))
            {
                Image copy = new Bitmap(img);
                Image old = preview.Image;
                preview.Image = copy;
                if (old != null) old.Dispose();
            }
            lblPage.Text = string.Format("Страница {0} из {1}", currentPage + 1, pages.Count);
        }

        private string DefaultFileName()
        {
            string ext = cmbFormat.SelectedIndex == 1 ? ".jpg" : ".pdf";
            return "scan_" + DateTime.Now.ToString("yyyy-MM-dd_HH-mm-ss", CultureInfo.InvariantCulture) + ext;
        }

        private void WriteScanTo(string path)
        {
            string ext = Path.GetExtension(path).ToLowerInvariant();
            if (ext == ".pdf")
            {
                PdfWriter.SaveJpegs(pages, path);
            }
            else if (ext == ".jpg" || ext == ".jpeg")
            {
                if (pages.Count == 1)
                    File.WriteAllBytes(path, pages[0]);
                else
                {
                    string basePath = Path.Combine(Path.GetDirectoryName(path), Path.GetFileNameWithoutExtension(path));
                    for (int i = 0; i < pages.Count; i++)
                        File.WriteAllBytes(basePath + "_p" + (i + 1) + ".jpg", pages[i]);
                }
            }
            else throw new Exception("Поддерживаются только .pdf и .jpg");
        }

        private void SaveQuick()
        {
            if (pages.Count == 0) return;
            string dir = txtScanDir.Text.Trim();
            if (string.IsNullOrEmpty(dir)) dir = cfg.SaveDir;
            try { if (!Directory.Exists(dir)) Directory.CreateDirectory(dir); }
            catch { MessageBox.Show("Папка сохранения недоступна: " + dir); return; }
            SetSaveDir(dir);
            try
            {
                string baseName = "scan_" + DateTime.Now.ToString("yyyy-MM-dd_HH-mm-ss", CultureInfo.InvariantCulture);
                string path = Path.Combine(dir, baseName + (cmbFormat.SelectedIndex == 1 ? ".jpg" : ".pdf"));
                WriteScanTo(path);
                lblScanStatus.Text = "Сохранено: " + dir;
            }
            catch (Exception ex) { MessageBox.Show("Ошибка сохранения: " + ex.Message); }
        }

        private void SaveCurrent()
        {
            if (pages.Count == 0) return;
            string startDir = txtScanDir.Text.Trim();
            if (string.IsNullOrEmpty(startDir) || !Directory.Exists(startDir)) startDir = cfg.SaveDir;
            if (!Directory.Exists(startDir))
            {
                try { Directory.CreateDirectory(startDir); }
                catch { MessageBox.Show("Папка сохранения недоступна: " + startDir); return; }
            }
            SaveFileDialog d = new SaveFileDialog
            {
                InitialDirectory = startDir,
                RestoreDirectory = true,
                FileName = DefaultFileName(),
                Filter = cmbFormat.SelectedIndex == 1 ? "JPEG (*.jpg)|*.jpg" : "PDF (*.pdf)|*.pdf|JPEG (*.jpg)|*.jpg"
            };
            if (d.ShowDialog() != DialogResult.OK) return;
            try
            {
                WriteScanTo(d.FileName);
                lblScanStatus.Text = "Сохранено: " + d.FileName;
                SetSaveDir(Path.GetDirectoryName(d.FileName));
            }
            catch (Exception ex) { MessageBox.Show("Ошибка сохранения: " + ex.Message); }
        }

        private void OpenFolder(string dir)
        {
            if (!Directory.Exists(dir))
            {
                try { Directory.CreateDirectory(dir); }
                catch { MessageBox.Show("Папка не существует: " + dir); return; }
            }
            Process.Start("explorer.exe", dir);
        }

        private void DoOcr(bool scanFirst)
        {
            if (scanFirst)
            {
                DoScan();
                if (pages.Count == 0) return;
            }
            if (pages.Count == 0) { MessageBox.Show("Сначала отсканируйте страницу."); return; }
            btnOcr.Enabled = false;
            btnOcrScanSave.Enabled = false;
            lblScanStatus.Text = "Распознавание текста…";
            Application.DoEvents();
            try
            {
                string lang = cmbOcrLang.SelectedItem != null ? cmbOcrLang.SelectedItem.ToString() : "ru";
                StringBuilder all = new StringBuilder();
                for (int i = 0; i < pages.Count; i++)
                {
                    if (pages.Count > 1) all.AppendLine("=== Страница " + (i + 1) + " ===");
                    all.AppendLine(OcrHelper.Recognize(pages[i], lang));
                }
                rtbOcr.Text = all.ToString().Trim();
                tabs.SelectedIndex = 1;
                lblScanStatus.Text = "Распознавание завершено";
            }
            catch (Exception ex)
            {
                MessageBox.Show("Ошибка OCR: " + ex.Message +
                    "\n\nПроверьте, установлен ли языковой пакет распознавания в Windows (Параметры → Время и язык → Языки).",
                    "M428 Tool", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                lblScanStatus.Text = "Ошибка OCR";
            }
            finally { btnOcr.Enabled = true; btnOcrScanSave.Enabled = true; }
        }

        private void SaveOcrText()
        {
            if (string.IsNullOrEmpty(rtbOcr.Text)) { MessageBox.Show("Нет распознанного текста."); return; }
            SaveFileDialog d = new SaveFileDialog { FileName = "ocr_" + DateTime.Now.ToString("yyyy-MM-dd_HH-mm-ss", CultureInfo.InvariantCulture) + ".txt", Filter = "Текст (*.txt)|*.txt" };
            if (d.ShowDialog() == DialogResult.OK)
                File.WriteAllText(d.FileName, rtbOcr.Text, new UTF8Encoding(true));
        }

        private void DoPrint()
        {
            string file = txtFilePath.Text.Trim();
            if (string.IsNullOrEmpty(file) || !File.Exists(file)) { MessageBox.Show("Выберите файл для печати."); return; }
            try
            {
                if (rdoIpp.Checked)
                {
                    string ext = Path.GetExtension(file).ToLowerInvariant();
                    byte[] data;
                    string mime;
                    if (ext == ".pdf")
                    {
                        data = File.ReadAllBytes(file);
                        mime = "application/pdf";
                    }
                    else if (ext == ".jpg" || ext == ".jpeg" || ext == ".png" || ext == ".bmp" || ext == ".gif")
                    {
                        using (Image img = Image.FromFile(file))
                        using (MemoryStream jpg = new MemoryStream())
                        {
                            using (Image bmp = new Bitmap(img)) bmp.Save(jpg, ImageFormat.Jpeg);
                            List<byte[]> list = new List<byte[]>();
                            list.Add(jpg.ToArray());
                            string tmp = Path.Combine(Path.GetTempPath(), "m428_print.pdf");
                            PdfWriter.SaveJpegs(list, tmp);
                            data = File.ReadAllBytes(tmp);
                            mime = "application/pdf";
                            try { File.Delete(tmp); } catch { }
                        }
                    }
                    else if (ext == ".txt")
                    {
                        data = File.ReadAllBytes(file);
                        mime = "text/plain";
                    }
                    else throw new Exception("Этот формат поддерживается только через драйвер Windows.");

                    btnPrint.Enabled = false;
                    Cursor = Cursors.WaitCursor;
                    Application.DoEvents();
                    try { IppPrint.Send(Ip, data, mime); }
                    finally { btnPrint.Enabled = true; Cursor = Cursors.Default; }
                    MessageBox.Show("Документ отправлен на принтер по IP (" + Ip + ").", "Печать");
                }
                else
                {
                    if (cmbPrinters.SelectedItem == null) { MessageBox.Show("Не найдено установленных принтеров."); return; }
                    string printer = cmbPrinters.SelectedItem.ToString();
                    ProcessStartInfo psi = new ProcessStartInfo();
                    psi.FileName = file;
                    psi.Verb = "printto";
                    psi.Arguments = "\"" + printer + "\"";
                    psi.UseShellExecute = true;
                    psi.WindowStyle = ProcessWindowStyle.Hidden;
                    Process.Start(psi);
                    MessageBox.Show("Задание отправлено на принтер:\n" + printer, "Печать");
                }
            }
            catch (Exception ex) { MessageBox.Show("Не удалось напечатать: " + ex.Message, "Ошибка печати"); }
        }

        private static void OpenUrl(string url)
        {
            try { Process.Start(url); } catch (Exception ex) { MessageBox.Show(ex.Message); }
        }
    }

    internal static class Program
    {
        [STAThread]
        private static void Main()
        {
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.Run(new MainForm());
        }
    }
}
