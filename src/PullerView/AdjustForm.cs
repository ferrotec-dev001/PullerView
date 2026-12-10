// AdjustForm.cs — 画像調整画面（V2-v23）
// 最新の画像（解析する範囲）を見ながら、画像の明るさ（黒レベル・白レベル・ガンマ）と凹凸強調を工程ごとに調整する。
// V2-v24: 調整は解析の前に掛ける。解析と表示が同じ画像を使う（検出結果が変わる）。
using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace PullerView
{
    public class AdjustPanel : DarkPanel
    {
        readonly int pi; readonly VisionProcCfg pc; readonly bool oAdj; readonly int oB, oW; readonly double oG, oD, oS;
        byte[] px; int iw, ih, ibpp = 3, imgProc = -1; long seen = -1; Bitmap prev; int view; /* 0=調整後 1=調整前 */ readonly int[] hist = new int[256]; int histMax = 1; readonly Timer tm = new Timer();
        public event Action<bool> Done;
        const int AreaW = 688, AreaH = 470;
        public AdjustPanel(int proc)
        {
            pi = proc; pc = VisionCfg.P[proc]; oAdj = pc.DispAdj; oB = pc.DispBlack; oW = pc.DispWhite; oG = pc.DispGamma; oD = pc.DispDetail; oS = pc.Sharp;
            Fetch(); tm.Interval = 1000; tm.Tick += delegate { if (VV.Frames != seen) { Fetch(); Invalidate(); } }; tm.Start();
        }
        protected override void Dispose(bool disposing) { if (disposing) { tm.Stop(); tm.Dispose(); if (prev != null) prev.Dispose(); } base.Dispose(disposing); }
        protected override void OnTouched() { Clamp(); Render(); M.Fire(); }
        void Set(Action a) { a(); Touch(); }
        public void Cancel() { pc.DispAdj = oAdj; pc.DispBlack = oB; pc.DispWhite = oW; pc.DispGamma = oG; pc.DispDetail = oD; pc.Sharp = oS; }
        void Clamp()
        {
            pc.DispBlack = Math.Max(0, Math.Min(254, pc.DispBlack)); pc.DispWhite = Math.Max(pc.DispBlack + 1, Math.Min(255, pc.DispWhite));
            pc.DispGamma = Math.Max(0.2, Math.Min(3, pc.DispGamma)); pc.DispDetail = Math.Max(0, Math.Min(8, pc.DispDetail)); pc.Sharp = Math.Max(0, Math.Min(10, pc.Sharp));
        }
        double lastSharp = -1;
        void Fetch()
        {
            byte[] p; int w, h, bpp, proc; long no;
            if (!VV.LatestCrop(out p, out w, out h, out bpp, out proc, out no)) { seen = VV.Frames; return; }
            px = p; iw = w; ih = h; ibpp = bpp; imgProc = proc; seen = no; lastSharp = proc >= 0 ? VisionCfg.P[proc].Sharp : 0;
            Array.Clear(hist, 0, 256); int step = Math.Max(1, (int)Math.Sqrt((double)w * h / 200000));   // 明るさの分布（赤。約 20 万点）
            for (int y = 0; y < h; y += step) { int row = y * w * bpp + 2; for (int x = 0; x < w; x += step) hist[p[row + x * bpp]]++; }
            histMax = 1; for (int i = 1; i < 255; i++) if (hist[i] > histMax) histMax = hist[i];
            Render();
        }
        void Render()
        {
            if (px == null) return;
            if (imgProc == pi && lastSharp != pc.Sharp) { lastSharp = pc.Sharp; Fetch(); return; }   // 鮮鋭化を変えたら切り出しからやり直す
            try
            {
                int dw = AreaW - 16, dh = (int)Math.Round(dw * (double)ih / iw); if (dh > AreaH - 16) { dh = AreaH - 16; dw = (int)Math.Round(dh * (double)iw / ih); }
                bool adj = view == 0 && pc.DispAdj; byte[] src = adj ? VV.Adjust(px, 0, iw, ih, iw * ibpp, false, ibpp, pc) : px;   // 解析と同じ処理（V2-v24）
                double sc; Bitmap b = VV.RenderDisp(src, 0, iw, ih, iw * ibpp, false, ibpp, Math.Max(16, Math.Min(dw, iw)), adj ? pc : null, out sc); if (prev != null) prev.Dispose(); prev = b;
            }
            catch (Exception ex) { M.Log("画像調整: プレビューを作れません — " + ex.Message); }
        }
        /// <summary>明るさの分布から黒レベル・白レベルを決める（暗い側 5%・明るい側 0.5% を切り捨て）。</summary>
        void Auto()
        {
            if (px == null) return; long tot = 0; for (int i = 0; i < 256; i++) tot += hist[i]; if (tot == 0) return;
            long acc = 0; int b = 0, wv = 255; for (int i = 0; i < 256; i++) { acc += hist[i]; if (acc >= tot * 0.05) { b = i; break; } }
            acc = 0; for (int i = 255; i >= 0; i--) { acc += hist[i]; if (acc >= tot * 0.005) { wv = i; break; } }
            if (wv - b < 16) { b = Math.Max(0, wv - 16); wv = Math.Min(255, b + 16); }
            pc.DispAdj = true; pc.DispBlack = Math.Min(254, b); pc.DispWhite = wv; pc.DispGamma = 1.0; if (pc.DispDetail <= 0) pc.DispDetail = 2; view = 0; Touch();
        }
        Rectangle Btn(Graphics g, int x, int y, string s, bool on, Action a, string tip)
        {
            int w = (int)TW(g, s, 9.5f) + 28; Rectangle r = new Rectangle(x, y, w, 32); Box(g, r, Hover(r) ? Color.FromArgb(0x5A, 0x5A, 0x66) : BTN, on ? CY : (Color?)null, 8, 1); TxtC(g, s, 9.5f, on ? CY : WH, r, false); Add(r, a, tip); return r;
        }
        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics; BeginPaint(g);
            Rectangle area = new Rectangle(12, 12, AreaW, AreaH); Box(g, area, CARD, null, 10, 1);
            if (prev == null) TxtC(g, Lx.T("画像待ち（画像を 1 枚受け取ると表示します）", "Waiting for an image", "等待图像（收到 1 张图像后显示）"), 10f, GR, area, false);
            else
            {
                int dh = area.Height - 16, dw = (int)Math.Round(dh * (double)prev.Width / prev.Height); if (dw > area.Width - 16) { dw = area.Width - 16; dh = (int)Math.Round(dw * (double)prev.Height / prev.Width); }
                Rectangle ir = new Rectangle(area.X + (area.Width - dw) / 2, area.Y + (area.Height - dh) / 2, dw, dh);
                g.InterpolationMode = InterpolationMode.HighQualityBilinear; g.DrawImage(prev, ir);
                // 明るさの分布と、黒レベル・白レベルの位置
                Rectangle hr = new Rectangle(area.Right - 8 - 266, area.Y + 8, 266, 74); using (SolidBrush b = new SolidBrush(Color.FromArgb(190, 0x14, 0x14, 0x18))) g.FillRectangle(b, hr);
                using (Pen p = new Pen(Color.FromArgb(0xB0, 0xB0, 0xB8))) for (int i = 0; i < 256; i++) { int hh = (int)Math.Min(58, 58.0 * hist[i] / histMax); if (hh > 0) g.DrawLine(p, hr.X + 5 + i, hr.Bottom - 4, hr.X + 5 + i, hr.Bottom - 4 - hh); }
                if (pc.DispAdj) using (Pen p = new Pen(CY, 1.5f)) { g.DrawLine(p, hr.X + 5 + pc.DispBlack, hr.Y + 12, hr.X + 5 + pc.DispBlack, hr.Bottom - 3); g.DrawLine(p, hr.X + 5 + pc.DispWhite, hr.Y + 12, hr.X + 5 + pc.DispWhite, hr.Bottom - 3); }
                Txt(g, Lx.T("明るさの分布（左=暗 右=明）", "Brightness histogram (dark → bright)", "亮度分布（左=暗 右=亮）"), 7f, GR, hr.X + 4, hr.Y - 1, false);
                string tag = view == 0 ? (pc.DispAdj ? Lx.T("調整後", "Adjusted", "调整后") : Lx.T("調整 OFF", "Adjust OFF", "调整 OFF")) : Lx.T("調整前", "Before", "调整前");
                using (SolidBrush b = new SolidBrush(Color.FromArgb(190, 0x14, 0x14, 0x18))) g.FillRectangle(b, area.X + 8, area.Y + 8, TW(g, tag, 9f) + 12, 22); Txt(g, tag, 9f, view == 0 && pc.DispAdj ? CY : AMB, area.X + 14, area.Y + 10, false);
            }
            int y = 490, x = 24;
            ToggleRow(g, x, y, 250, Lx.T("画像を調整する（" + pc.Name + "）", "Adjust the image (" + pc.Name + ")", "调整图像（" + pc.Name + "）"), pc.DispAdj, delegate (bool v) { Set(delegate { pc.DispAdj = v; if (v) view = 0; }); });
            int bx = x + 266; bx += Segment(g, bx, y + 1, 32, new[] { Lx.T("調整後", "After", "调整后"), Lx.T("調整前", "Before", "调整前") }, view, delegate (int i) { view = i; Render(); Invalidate(); }, 9f, 16) + 10;
            bx = Btn(g, bx, y + 1, Lx.T("自動調整", "Auto", "自动调整"), false, Auto, Lx.T("この画像の明るさの分布から黒レベル・白レベルを決めます", "Set black/white levels from this image's histogram", "根据此图像的亮度分布决定黑电平和白电平")).Right + 8;
            Btn(g, bx, y + 1, Lx.T("初期値", "Reset", "初始值"), false, delegate { Set(delegate { pc.DispBlack = 0; pc.DispWhite = 255; pc.DispGamma = 1.0; pc.DispDetail = 0; }); }, null);
            string[] lb = { Lx.T("黒レベル", "Black level", "黑电平"), Lx.T("白レベル", "White level", "白电平"), Lx.T("ガンマ", "Gamma", "伽马"), Lx.T("凹凸強調", "Detail", "凹凸强调"), Lx.T("鮮鋭化", "Sharpen", "锐化") };
            Func<double>[] gt = { delegate { return pc.DispBlack; }, delegate { return pc.DispWhite; }, delegate { return pc.DispGamma; }, delegate { return pc.DispDetail; }, delegate { return pc.Sharp; } };
            Action<double>[] st = { delegate (double v) { pc.DispBlack = (int)Math.Round(v); }, delegate (double v) { pc.DispWhite = (int)Math.Round(v); }, delegate (double v) { pc.DispGamma = v; }, delegate (double v) { pc.DispDetail = v; }, delegate (double v) { pc.Sharp = v; } };
            double[] mn = { 0, 1, 0.2, 0, 0 }, mx = { 254, 255, 3, 8, 10 }, sp = { 5, 5, 0.1, 0.5, 0.5 };
            for (int i = 0; i < 5; i++)
            {
                int fx = x + i * 134, ii = i; Txt(g, lb[i], 8.5f, GR, fx, y + 42, false);
                NumField nf = Field("adj" + i, lb[i], gt[i], st[i], i < 2, new Rectangle(fx, y + 60, 100, 32), mn[i], mx[i], sp[i]); NumBox(g, nf.R, nf, "");
                Slider(g, new Rectangle(fx - 8, y + 94, 116, 26), gt[i](), mn[i], mx[i], delegate (double v) { st[ii](ii < 2 ? Math.Round(v) : Math.Round(v * 10) / 10); Touch(); }, CY);
            }
            Txt(g, Lx.T("ここでの調整は解析と表示の両方に効きます（調整後の画像で晶線を検出します。検出結果が変わるので、閾値を確認してください）",
                         "These adjustments affect both the analysis and the display (seams are detected on the adjusted image; check the thresholds)",
                         "此处的调整同时影响解析和显示（用调整后的图像检出晶线。检出结果会变化，请确认阈值）"), 7.5f, AMB, x, y + 124, false);
            if (px != null) Txt(g, Lx.T("解析範囲 ", "Analysed area ", "解析范围 ") + iw + "×" + ih + (imgProc >= 0 && imgProc != pi ? Lx.T("　※ 表示中の画像は別の工程（" + VisionCfg.P[imgProc].Name + "）のものです", "   * The image shown belongs to another process (" + VisionCfg.P[imgProc].Name + ")", "　※ 显示的图像属于其他工程（" + VisionCfg.P[imgProc].Name + "）") : ""), 7.5f, imgProc >= 0 && imgProc != pi ? AMB : GR, x, y + 140, false);
            string[] bt = { Lx.T("キャンセル", "Cancel", "取消"), "OK" };
            for (int i = 0; i < 2; i++)
            {
                Rectangle r = new Rectangle(700 - 12 - (2 - i) * 118 + 6, Height - 10 - 30, 112, 30); bool ok = i == 1; Box(g, r, ok ? (Hover(r) ? ControlPaint.Light(CY, 0.3f) : CY) : Hover(r) ? Color.FromArgb(0x5A, 0x5A, 0x66) : BTN, null, 8, 1); TxtC(g, bt[i], 10f, ok ? DK : WH, r, ok);
                Add(r, delegate { if (ok && !CommitIfValid()) return; if (!ok) Cancel(); else Clamp(); if (Done != null) Done(ok); }, null);
            }
            DrawNumPad(g, 712, Lx.T("・つまみのドラッグでも調整可", "- Sliders can also be dragged", "・也可拖动滑块调整"));
        }
    }
    public class AdjustForm : Form
    {
        readonly AdjustPanel p;
        public AdjustForm(int proc)
        {
            Text = Lx.T("画像調整 — ", "Image adjust — ", "图像调整 — ") + VisionCfg.P[proc].Name; FormBorderStyle = FormBorderStyle.FixedDialog; MaximizeBox = MinimizeBox = false; ShowInTaskbar = false; StartPosition = FormStartPosition.CenterParent; TopMost = true;
            ClientSize = new Size(1000, 672); BackColor = DarkPanel.BG; p = new AdjustPanel(proc); p.Bounds = new Rectangle(0, 0, 1000, 672); Controls.Add(p);
            bool closed = false; p.Done += delegate (bool ok) { closed = true; DialogResult = ok ? DialogResult.OK : DialogResult.Cancel; Close(); };
            FormClosing += delegate { if (!closed) p.Cancel(); M.Fire(); };   // × で閉じたときはキャンセル扱い
        }
    }
}
