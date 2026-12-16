// PullerView メインウィンドウ（モック）— 式样 r2/r3「最大化／最小化」デザイン準拠
//   タイトル行: "PullerView" + 現在工程(白箱) + 歯車(設定) + ○矢印(最小化/最大化)
//   グラフ枠  : 管理項目名 [単位] / 暗灰プロット / 緑点線 PV / USL,LSL=赤 UCL,LCL=青 SV=白 / 右側に値ラベル / X軸=結晶長さ(縦書き)
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.Runtime.InteropServices;
using System.Reflection;
using System.Windows.Forms;

namespace PullerView
{

public partial class Surface
{
    public PullerViewForm Owner; Timer tick;
    public void StopTimer() { try { if (tick != null) { tick.Stop(); tick.Dispose(); tick = null; } } catch (Exception) { } }
    public int Width { get { return CurW; } }
    public const int W = 390, IconW = 44, TitleH = 30, PanelH = 154, CmtH = 20, Gap = 2, Margin = 5;
    public static int CurW { get { return M.IconMode ? IconW : (PaneOpen ? W2 : W); } }   // V2: 右欄（VisionView）を開いているときは幅 775   // アイコン表示時は幅 44   // 式样 r3 図: 幅 ≒1280×0.306, 4グラフ時高さ ≒1024×0.66
    public static readonly Color WinBg = Color.FromArgb(0x4D, 0x4D, 0x4D), PlotBg = Color.FromArgb(0x3C, 0x3C, 0x3C);
    static readonly Color ColUsl = Color.FromArgb(0xFF, 0x30, 0x30), ColUcl = Color.FromArgb(0x00, 0xB0, 0xF0), ColPv = Color.FromArgb(0x30, 0xFF, 0x30), ColSv = Color.White;
    public Rectangle GearRect, MinMaxRect, ProcModeRect; float mx; public event Action ProcModeClicked; ToolTip tip = MakeTip(); string lastTip = ""; public RectangleF ProcBoxRect;
    static ToolTip MakeTip() { ToolTip t = new ToolTip(); t.IsBalloon = true; t.ToolTipIcon = ToolTipIcon.Info; t.ToolTipTitle = "PullerView"; t.InitialDelay = 500; t.ReshowDelay = 300; t.AutoPopDelay = 10000; t.UseFading = true; return t; }
    public bool Dragging; Point dragStart, formStart; public event Action Moved; public event Action GearClicked; public event Action WriteClicked; public Rectangle WriteRect;   // V2-v21: データ書込みアイコン（カメラの左）

    static Surface()
    {
        Assembly a = Assembly.GetExecutingAssembly();
    }
    public Surface(PullerViewForm owner)
    {
        Owner = owner;
        tick = new Timer(); Timer t = tick; t.Interval = Math.Max(40, M.S.CmtTickMs); t.Tick += delegate { if (Owner.Closing) return; int ti = Math.Max(40, M.S.CmtTickMs); if (t.Interval != ti) t.Interval = ti; if (M.CommentItems().Count > 0 || !M.DataOk) { mx += 0.6f * M.S.CmtSpeed * ti / 40f; Owner.RedrawScroll(); } else if (mx != 0) { mx = 0; Owner.Redraw(); } }; t.Start();
    }
    Point PointToClient(Point p) { return Owner.PointToClient(p); }
    Form FindForm() { return Owner; }
    void Invalidate(Rectangle r) { Owner.Redraw(); }
    Cursor Cursor { set { Owner.Cursor = value; } }
    // 透過: 背景のみ透過モードでは背景色に alpha を付け、線・文字は不透明のまま
    static int BgAlpha { get { return M.S.BgOnly ? (int)Math.Round(255 * M.S.OpacityPct / 100.0) : 255; } }
    static Color A(Color c) { return Color.FromArgb(BgAlpha, c); }
    public static bool CommentShown { get { return true; } }   // コメント行は常時表示（2026-10-20 中村氏決定）
    public static int TotalHeight()
    {
        if (M.IconMode) return TitleH;
        int h = TitleH;
        if (CommentShown) h += CmtH;
        if (M.Maximized) { int n = M.Active().Count; if (n > 0) h += n * (PanelH + Gap) + Margin; else h += 24; }
        if (PaneOpen) h = Math.Max(h, PaneH);   // V2: 右欄を開いているときは 4 グラフ時の高さを確保
        else if (!M.Maximized) h += Margin;   // 最小化時: コメント枠の下にも左右と同じクリアランス（Margin）を確保し、外枠線に隠れないようにする
        return h;
    }
    /// <summary>データ書込みアイコン（鉛筆＋書込み先の線）。白のベクタ描画。</summary>
    static void DrawWriteIcon(Graphics g, Rectangle r)
    {
        float x = r.X, y = r.Y;
        using (Pen p = new Pen(Color.White, 1.6f)) using (SolidBrush b = new SolidBrush(Color.White))
        {
            p.LineJoin = LineJoin.Round;
            g.DrawPolygon(p, new[] { new PointF(x + 14.5f, y + 3.5f), new PointF(x + 18.5f, y + 7.5f), new PointF(x + 9f, y + 17f), new PointF(x + 5f, y + 13f) });   // 軸
            g.FillPolygon(b, new[] { new PointF(x + 5f, y + 13f), new PointF(x + 9f, y + 17f), new PointF(x + 3.5f, y + 18.5f) });   // 先
            g.DrawLine(p, x + 12.2f, y + 5.8f, x + 16.2f, y + 9.8f);
            g.DrawLine(p, x + 11.5f, y + 19f, x + 19f, y + 19f);   // 書込み先
        }
    }
    static Font F(float pt, FontStyle st) { return new Font(M.FontName(), pt, st, GraphicsUnit.Point); }

    public void OnMouseDown(MouseEventArgs e)
    {
        if (e.Button != MouseButtons.Left) return;
        if (M.IconMode) { Dragging = true; dragStart = Control.MousePosition; formStart = FindForm().Location; return; }   // v50: アイコン化中もドラッグで移動（復帰はダブルクリック）
        if (GearRect.Contains(e.Location)) { if (GearClicked != null) GearClicked(); return; }
        if (WriteRect.Contains(e.Location)) { if (WriteClicked != null) WriteClicked(); return; }
        if (!VisionRect.IsEmpty && VisionRect.Contains(e.Location))
        {   // V2: 右欄（VisionView）の開閉。最小化中に押したときは最大化して開く
            if (!M.Maximized) { M.Maximized = true; VisionIni.Pane = true; } else VisionIni.Pane = !VisionIni.Pane;
            M.Log("PullerView: VisionView 欄 " + (VisionIni.Pane ? "表示" : "非表示")); try { VisionIni.Save(); } catch (Exception) { } M.Fire(); return;
        }
        if (!SnapOkRect.IsEmpty && SnapOkRect.Contains(e.Location)) { SnapClick(false); return; }   // V2-v9: 「OKへ保存」「NGへ保存」
        if (!SnapNgRect.IsEmpty && SnapNgRect.Contains(e.Location)) { SnapClick(true); return; }
        if (ProcModeRect.Contains(e.Location)) { if (ProcModeClicked != null) ProcModeClicked(); return; }
        if (MinMaxRect.Contains(e.Location)) { M.Maximized = !M.Maximized; M.Log("PullerView: " + (M.Maximized ? "最大化" : "最小化")); M.Fire(); return; }
        if (GraphRect.Contains(e.Location)) { if (M.ViewEvents) { M.ViewEvents = false; M.Log("PullerView: グラフ表示"); M.Fire(); } return; }
        if (EventRect.Contains(e.Location)) { if (!M.ViewEvents) { M.ViewEvents = true; for (int i = 0; i < 4; i++) evScroll[i] = 0; M.Log("PullerView: イベントログ表示"); M.Fire(); } return; }
        int ep = EventPanelAt(e.Location); if (ep >= 0) { evDrag = true; evDragPanel = ep; evDragY = e.Y; evDragStart = evScroll[ep]; return; }   // イベント枠内のドラッグ＝その枠のスクロール（タッチ）
        Dragging = true; dragStart = Control.MousePosition; formStart = FindForm().Location;
    }
    public void OnMouseMove(MouseEventArgs e)
    {
        if (Dragging) { Point p = Control.MousePosition; FindForm().Location = new Point(formStart.X + p.X - dragStart.X, formStart.Y + p.Y - dragStart.Y); return; }
        if (evDrag) { SetEvScroll(evDragPanel, evDragStart + (e.Y - evDragY)); return; }
        string t = TipText(e.Location); bool hand = !M.IconMode && (SnapOkRect.Contains(e.Location) || SnapNgRect.Contains(e.Location) || GearRect.Contains(e.Location) || WriteRect.Contains(e.Location) || VisionRect.Contains(e.Location) || MinMaxRect.Contains(e.Location) || ProcModeRect.Contains(e.Location) || GraphRect.Contains(e.Location) || EventRect.Contains(e.Location));
        Cursor = hand ? Cursors.Hand : Cursors.SizeAll;
        if (t != lastTip) { lastTip = t; tip.SetToolTip(Owner, t); Invalidate(new Rectangle(0, 0, Width, TitleH)); }
    }
    /// <summary>バルーン説明（v50）。表示設定「バルーン説明」OFF なら空。</summary>
    string TipText(Point p)
    {
        if (!M.S.Tips) return "";
        if (M.IconMode) return Lx.T("アイコン表示中\nドラッグ: 移動　ダブルクリック: ウィンドウを表示\n右クリック: メニュー", "Icon mode\nDrag: move   Double-click: show window\nRight-click: menu", "图标模式\n拖动: 移动　双击: 显示窗口\n右键: 菜单");
        if (GearRect.Contains(p)) return Lx.T("設定\nグラフ設定（DataSetting.ini）／ログ設定／表示設定を開きます", "Settings\nOpens Graph settings (DataSetting.ini) / Log settings / Display settings", "设置\n打开图表设置（DataSetting.ini）/日志设置/显示设置");
        if (WriteRect.Contains(p)) return Lx.T("データ書込み\nRemotingService 経由で PLC へ値を書き込むウィンドウを開きます（テスト用）", "Data write\nOpens the window for writing values to the PLC via RemotingService (for testing)", "数据写入\n打开通过 RemotingService 向 PLC 写入数值的窗口（测试用）");
        if (VisionRect.Contains(p)) return Lx.T("VisionView（晶線解析）\n右欄（判定・真偽度・解析画像・座標展開グラフ）を開く／畳む", "VisionView (seam analysis)\nShow / hide the right pane (judgement, confidence, image, unfolded graph)", "VisionView（晶线解析）\n打开／收起右栏（判定・真伪度・解析图像・坐标展开图）");
        if (SnapOkRect.Contains(p)) return Lx.T("OKへ保存\n表示中の画像を OK_SNAP フォルダへ保存します（判定基準は変わりません）", "Save to OK\nSaves the displayed image to the OK_SNAP folder (judgement criteria are not changed)", "保存到 OK\n将当前图像保存到 OK_SNAP 文件夹（不改变判定基准）");
        if (SnapNgRect.Contains(p)) return Lx.T("NGへ保存\n表示中の画像を NG_SNAP フォルダへ保存します（判定基準は変わりません）", "Save to NG\nSaves the displayed image to the NG_SNAP folder (judgement criteria are not changed)", "保存到 NG\n将当前图像保存到 NG_SNAP 文件夹（不改变判定基准）");
        if (MinMaxRect.Contains(p)) return M.Maximized ? Lx.T("最小化\nグラフを隠してタイトル行とコメント行だけにします", "Minimize\nHides the graphs, leaving the title and comment rows", "最小化\n隐藏图表，只保留标题行和注释行") : Lx.T("最大化\nグラフ（最大 4 つ）を表示します", "Maximize\nShows the graphs (up to 4)", "最大化\n显示图表（最多 4 个）");
        if (GraphRect.Contains(p)) return Lx.T("グラフ表示\n監視項目のトレンドと上下限を表示します", "Graph view\nShows trends and limits of the monitored items", "图表显示\n显示监视项目的趋势和上下限");
        if (EventRect.Contains(p)) return Lx.T("イベントログ表示\n監視項目ごとの枠に、上下限超過・復帰・判定開始などのイベントを表示します", "Event log view\nShows limit violations, recoveries and judgement events per monitored item", "事件日志显示\n按监视项目显示超限、恢复、判定开始等事件");
        if (ProcModeRect.Contains(p)) return M.ProcAuto ? Lx.T("工程追従: 自動\nVB_FERROTEC の工程に同期してグラフを切り替えます\nクリックで手動（工程を固定）に切替", "Process tracking: Auto\nGraphs follow the VB_FERROTEC process\nClick to switch to manual (fixed process)", "工序跟踪: 自动\n图表跟随 VB_FERROTEC 的工序切换\n点击切换为手动（固定工序）")
                                               : Lx.T("工程追従: 手動（" + M.Procs[M.S.ManualProc] + " に固定）\nクリックで自動追従に戻す／工程を選択", "Process tracking: Manual (fixed to " + M.Procs[M.S.ManualProc] + ")\nClick to return to auto / select a process", "工序跟踪: 手动（固定为 " + M.Procs[M.S.ManualProc] + "）\n点击恢复自动/选择工序");
        if (ProcBoxRect.Contains(p)) return Lx.T("現在の工程: " + M.Procs[M.Proc] + "（" + (M.ProcAuto ? "自動追従" : "手動固定") + "）\nDataSetting.ini のこの工程のグラフ設定を表示しています", "Current process: " + M.Procs[M.Proc] + " (" + (M.ProcAuto ? "auto" : "manual") + ")\nShowing this process's graph settings from DataSetting.ini", "当前工序: " + M.Procs[M.Proc] + "（" + (M.ProcAuto ? "自动跟踪" : "手动固定") + "）\n显示 DataSetting.ini 中该工序的图表设置");
        if (p.Y < TitleH) return Lx.T("タイトル行\nダブルクリック: アイコン化　ドラッグ: 移動　右クリック: メニュー", "Title row\nDouble-click: iconify   Drag: move   Right-click: menu", "标题行\n双击: 图标化　拖动: 移动　右键: 菜单");
        return "";
    }
    public void OnMouseUp(MouseEventArgs e) { if (Dragging) { Dragging = false; if (Moved != null) Moved(); } evDrag = false; }
    public void OnMouseWheel(MouseEventArgs e) { if (!M.ViewEvents) return; int ep = EventPanelAt(e.Location); if (ep < 0) return; SetEvScroll(ep, evScroll[ep] + (e.Delta > 0 ? 30 : -30)); }
    /// <summary>タイトル行（ロゴ・工程名・アイコン類のある行）のダブルクリックでアイコン表示へ（2026-10-23 中村氏要望）。各アイコン上は除く。</summary>
    public void OnMouseDoubleClick(MouseEventArgs e)
    {
        if (e.Button != MouseButtons.Left) return;
        if (M.IconMode) { Dragging = false; M.RestoreFromIcon(); return; }   // v50: アイコンはダブルクリックで復帰
        if (e.Y >= TitleH || GearRect.Contains(e.Location) || WriteRect.Contains(e.Location) || VisionRect.Contains(e.Location) || MinMaxRect.Contains(e.Location) || ProcModeRect.Contains(e.Location) || GraphRect.Contains(e.Location) || EventRect.Contains(e.Location)) return;
        Dragging = false; M.EnterIcon("タイトル行ダブルクリック");
    }
    public void OnMouseLeave(EventArgs e) { lastTip = ""; Invalidate(new Rectangle(0, 0, Width, TitleH)); }

    public static GraphicsPath Rounded(RectangleF r, float rad)
    {
        GraphicsPath p = new GraphicsPath(); float d = rad * 2;
        p.AddArc(r.X, r.Y, d, d, 180, 90); p.AddArc(r.Right - d, r.Y, d, d, 270, 90); p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90); p.AddArc(r.X, r.Bottom - d, d, d, 90, 90); p.CloseFigure(); return p;
    }

    // V2-v20: コメント行の文字だけを描く。スクロール中は 40 ms ごとに動くので、他の部分（グラフ・画像）は描き直さず、作っておいた絵に文字だけを重ねる
    public bool SkipCmtText; public Rectangle CmtRect;
    public void DrawCmtText(Graphics g, RectangleF cr)
    {
            List<string> items = M.CommentItems(); bool scroll = items.Count > 0 || !M.DataOk;
            string txt = !M.DataOk
                ? (!M.HostAlive
                    ? (M.Sim ? Lx.T("単体起動中 — VB_FERROTEC.exe（frmAutoStatus）未検出。接続を待っています", "Standalone — VB_FERROTEC.exe (frmAutoStatus) not detected. Waiting for connection", "单机运行中 — 未检测到 VB_FERROTEC.exe（frmAutoStatus）。等待连接")
                             : Lx.T("VB_FERROTEC.exe（frmAutoStatus）未検出 — ", "VB_FERROTEC.exe (frmAutoStatus) not detected — ", "未检测到 VB_FERROTEC.exe（frmAutoStatus）— ") + M.HostInfo)
                    : Lx.T("通信断（VB_FERROTEC.exe からのデータ待ち） — ", "No data (waiting for VB_FERROTEC.exe) — ", "通信中断（等待 VB_FERROTEC.exe 数据）— ") + M.HostInfo)
                : items.Count > 0 ? string.Join("　　", items.ToArray())
                : (M.IsTarget(M.Proc) ? Lx.T("異常なし", "No alarm", "无异常") : Lx.T("工程 ", "Process ", "工序 ") + M.Procs[M.Proc] + Lx.T("：監視対象外", ": not monitored", "：不在监视范围"));
            Color tc = !M.DataOk ? Color.FromArgb(0xFF, 0x90, 0x60) : items.Count > 0 ? M.S.CmtColor : Color.FromArgb(0xC0, 0xC0, 0xC0);
            g.SetClip(cr);
            using (Font f = F(M.S.CmtSize, scroll ? FontStyle.Bold : FontStyle.Regular)) using (SolidBrush b = new SolidBrush(tc))
            {
                SizeF sz = g.MeasureString(txt, f); float yy = cr.Y + (cr.Height - sz.Height) / 2;
                if (scroll) { float period = sz.Width + 60; float off = ((mx % period) + period) % period; for (float x = (M.S.CmtLeft ? Width - off : off - period); x < Width + period; x += period) g.DrawString(txt, f, b, x, yy); }
                else g.DrawString(txt, f, b, cr.X + 6, yy);
            }
            g.ResetClip();
    }
    public void Render(Graphics g, int Height, bool layered)
    {
        g.SmoothingMode = SmoothingMode.AntiAlias; g.TextRenderingHint = M.TextHint(layered);
        g.Clear(Color.Transparent); CmtRect = Rectangle.Empty;
        using (GraphicsPath gp = Rounded(new RectangleF(0, 0, Width, Height), 8)) using (SolidBrush b = new SolidBrush(layered ? A(M.S.BgColor) : M.S.BgColor)) g.FillPath(b, gp);
        if (M.IconMode)
        {   // ---- アイコン表示: ロゴマークのみ（frmAutoStatus 未検出時など）。クリックで最小化ウィンドウへ復帰 ----
            Point mp0 = PointToClient(Control.MousePosition);
            if (new Rectangle(0, 0, Width, Height).Contains(mp0)) using (SolidBrush b = new SolidBrush(Color.FromArgb(40, 255, 255, 255))) using (GraphicsPath gp = Rounded(new RectangleF(0, 0, Width, Height), 8)) g.FillPath(b, gp);
            Logo.DrawMark(g, new RectangleF(11, 4, 22, 22));
            using (Pen pn = new Pen(Color.FromArgb(0xA0, 0xA0, 0xA0), 1f)) using (GraphicsPath gp = Rounded(new RectangleF(0.5f, 0.5f, Width - 1, Height - 1), 8)) g.DrawPath(pn, gp);
            GearRect = MinMaxRect = ProcModeRect = GraphRect = EventRect = WriteRect = VisionRect = SnapOkRect = SnapNgRect = Rectangle.Empty; for (int i = 0; i < 4; i++) EventAreas[i] = Rectangle.Empty;
            return;
        }
        // ---- タイトル行 ----
        Logo.Draw(g, M.S.Logo, new RectangleF(6, 4, 80, 22));   // ロゴ（案1 固定）
        RectangleF box = new RectangleF(M.S.Logo > 0 ? 100 : 84, 6, 66, 18); ProcBoxRect = box;   // 工程名の白箱: ロゴ（案1）に被らないよう x=100（式样図 84 から +16）
        using (GraphicsPath gp = Rounded(box, 2)) { g.FillPath(Brushes.White, gp); }
        using (Font f = F(9f, FontStyle.Regular)) { StringFormat sf = new StringFormat(); sf.Alignment = StringAlignment.Center; sf.LineAlignment = StringAlignment.Center; g.DrawString(M.Abbr, f, Brushes.Black, box, sf); }
        GearRect = new Rectangle(Width - 60, 4, 22, 22); MinMaxRect = new Rectangle(Width - 32, 4, 22, 22); ProcModeRect = new Rectangle(Width - 88, 4, 22, 22);   // 工程追従アイコンは歯車の左隣
        GraphRect = new Rectangle(Width - 150, 4, 22, 22); EventRect = new Rectangle(Width - 122, 4, 22, 22);   // v48: 表示切替（グラフ／イベントログ）は工程追従アイコンの左隣
        Point mp = PointToClient(Control.MousePosition);
        if (GearRect.Contains(mp)) using (SolidBrush b = new SolidBrush(Color.FromArgb(50, 255, 255, 255))) g.FillEllipse(b, GearRect);
        if (MinMaxRect.Contains(mp)) using (SolidBrush b = new SolidBrush(Color.FromArgb(50, 255, 255, 255))) g.FillEllipse(b, MinMaxRect);
        if (ProcModeRect.Contains(mp)) using (SolidBrush b = new SolidBrush(Color.FromArgb(50, 255, 255, 255))) g.FillEllipse(b, ProcModeRect);
        DrawProcMode(g, ProcModeRect, M.ProcAuto);
        if (GraphRect.Contains(mp)) using (SolidBrush b = new SolidBrush(Color.FromArgb(50, 255, 255, 255))) g.FillEllipse(b, GraphRect);
        if (EventRect.Contains(mp)) using (SolidBrush b = new SolidBrush(Color.FromArgb(50, 255, 255, 255))) g.FillEllipse(b, EventRect);
        DrawViewIcons(g, GraphRect, EventRect, M.ViewEvents);
        VisionRect = VisionCfg.Enable ? new Rectangle(Width - 178, 4, 22, 22) : Rectangle.Empty;   // V2: 右欄（VisionView）の表示切替（カメラのアイコン）
        if (!VisionRect.IsEmpty) { if (VisionRect.Contains(mp)) using (SolidBrush b = new SolidBrush(Color.FromArgb(50, 255, 255, 255))) g.FillEllipse(b, VisionRect); DrawCamIcon(g, VisionRect, VisionIni.Pane && M.Maximized); }
        WriteRect = new Rectangle(Width - (VisionRect.IsEmpty ? 178 : 206), 4, 22, 22);   // V2-v21: データ書込み（カメラのアイコンの左。カメラが無いときはその位置）
        if (WriteRect.Contains(mp)) using (SolidBrush b = new SolidBrush(Color.FromArgb(50, 255, 255, 255))) g.FillEllipse(b, WriteRect); DrawWriteIcon(g, WriteRect);
        if (!M.ProcAuto)   // 手動モード: 工程名の白箱を琥珀色にして「手動固定」を明示
        {
            using (GraphicsPath gp = Rounded(box, 2)) using (SolidBrush b = new SolidBrush(Color.FromArgb(0xFF, 0xC1, 0x07))) g.FillPath(b, gp);
            using (Font f = F(9f, FontStyle.Bold)) { StringFormat sf = new StringFormat(); sf.Alignment = StringAlignment.Center; sf.LineAlignment = StringAlignment.Center; g.DrawString(M.Abbr, f, Brushes.Black, box, sf); }
            using (Font f = F(6.5f, FontStyle.Regular)) g.DrawString(Lx.T("手動", "Manual", "手动"), f, new SolidBrush(Color.FromArgb(0xFF, 0xC1, 0x07)), box.Right + 3, 9);
        }
        if (VisionCfg.Enable && !PaneOpen) DrawJudgeBadge(g, box.Right + (M.ProcAuto ? 6 : 34), WriteRect.X - 4);   // V2: 右欄を畳んでいる間は判定をタイトル行に出す
        DrawGearSolid(g, GearRect);   // 歯車は白ベタ塗りのベクタ描画（透過を強めてもかすれない）
        DrawCircleArrow(g, MinMaxRect, M.Maximized);
        int y = TitleH;
        // ---- コメント行（常時表示。異常名称をスクロール、正常時は「異常なし」）----
        {
            Rectangle cr = new Rectangle(Margin, y + 1, Width - Margin * 2, CmtH - 2);
            using (GraphicsPath gp = Rounded(new RectangleF(cr.X, cr.Y, cr.Width, cr.Height), 3)) { using (SolidBrush b = new SolidBrush(A(Color.FromArgb(0x33, 0x33, 0x33)))) g.FillPath(b, gp); using (Pen p = new Pen(Color.FromArgb(0xA0, 0xA0, 0xA0), 1f)) g.DrawPath(p, gp); }
            CmtRect = Rectangle.Round(cr); if (!SkipCmtText) DrawCmtText(g, cr);
            y += CmtH;
        }
        // ---- グラフ／イベントログ（監視項目ごとの枠。v48: イベント表示は各監視項目の枠内にその項目のイベントをチャット形式で表示）----
        for (int i = 0; i < 4; i++) EventAreas[i] = Rectangle.Empty;
        if (M.Maximized)
        {
            List<GraphCfg> act = M.Active();
            if (act.Count == 0)
            {
                using (Font f = F(8.5f, FontStyle.Regular)) { string m = M.IsTarget(M.Proc) ? "有効なグラフ設定なし（DataSetting.ini）" : "工程 " + M.Procs[M.Proc] + " はグラフ対象外"; g.DrawString(m, f, Brushes.White, Margin + 4, y + 4); }
            }
            for (int i = 0; i < act.Count; i++)
            {
                Rectangle r = new Rectangle(Margin, y + i * (PanelH + Gap), W - Margin * 2, PanelH);
                if (M.ViewEvents) { EventAreas[i] = r; DrawEventPanel(g, r, act[i], M.Slots[act[i].N - 1], i); }
                else DrawGraph(g, r, act[i], M.Slots[act[i].N - 1]);
            }
        }
        SnapOkRect = SnapNgRect = Rectangle.Empty;
        if (PaneOpen) DrawVisionPane(g, W, TitleH + CmtH, Height);   // V2: 右欄（VisionView）
        // ---- 外枠（白・角丸）----
        using (Pen p = new Pen(Color.White, 2f)) using (GraphicsPath gp = Rounded(new RectangleF(1, 1, Width - 2, Height - 2), 7)) g.DrawPath(p, gp);
    }
    public Rectangle GraphRect, EventRect; public Rectangle[] EventAreas = new Rectangle[4];
    // ---- イベント表示のスクロール（監視項目の枠ごと。px、0=最新が下端）----
    int[] evScroll = new int[4], evTotal = new int[4]; int evDragY, evDragStart, evDragPanel; bool evDrag;
    int EventPanelAt(Point p) { if (!M.ViewEvents) return -1; for (int i = 0; i < 4; i++) if (!EventAreas[i].IsEmpty && EventAreas[i].Contains(p)) return i; return -1; }
    void SetEvScroll(int i, int v) { int max = Math.Max(0, evTotal[i] - (EventAreas[i].Height - 21 - 6)); evScroll[i] = Math.Max(0, Math.Min(max, v)); Owner.Redraw(); }
    /// <summary>表示切替アイコン（v48）。グラフ: 軸＋折れ線。イベントログ: 吹き出し＋行。選択中は水色、非選択は白。</summary>
    static void DrawViewIcons(Graphics g, Rectangle gr, Rectangle er, bool events)
    {
        GraphicsState st = g.Save(); g.SmoothingMode = SmoothingMode.AntiAlias;
        Color on = Color.FromArgb(0x4F, 0xC3, 0xF7), off = Color.White;
        // グラフ: L 字の軸と折れ線（上下限の点線つき）
        { Color c = events ? off : on; using (Pen p = new Pen(c, 1.6f)) { p.StartCap = p.EndCap = LineCap.Round;
            g.DrawLine(p, gr.X + 4, gr.Y + 3, gr.X + 4, gr.Bottom - 4); g.DrawLine(p, gr.X + 4, gr.Bottom - 4, gr.Right - 3, gr.Bottom - 4);
            g.DrawLines(p, new PointF[] { new PointF(gr.X + 6, gr.Bottom - 8), new PointF(gr.X + 9.5f, gr.Y + 11), new PointF(gr.X + 13, gr.Y + 14), new PointF(gr.X + 16, gr.Y + 6), new PointF(gr.Right - 3, gr.Y + 9) }); }
          using (Pen p = new Pen(Color.FromArgb(180, c), 1f)) { p.DashStyle = DashStyle.Dot; g.DrawLine(p, gr.X + 6, gr.Y + 5, gr.Right - 3, gr.Y + 5); }
          if (!events) using (SolidBrush b = new SolidBrush(c)) g.FillRectangle(b, gr.X + 3, gr.Bottom + 1, gr.Width - 6, 2); }
        // イベントログ: 吹き出し（角丸＋しっぽ）と 3 行
        { Color c = events ? on : off; using (Pen p = new Pen(c, 1.6f)) { p.LineJoin = LineJoin.Round;
            using (GraphicsPath gp = new GraphicsPath()) { RectangleF r = new RectangleF(er.X + 2.5f, er.Y + 3f, er.Width - 5, er.Height - 10); float d = 6;
                gp.AddArc(r.X, r.Y, d, d, 180, 90); gp.AddArc(r.Right - d, r.Y, d, d, 270, 90); gp.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
                gp.AddLine(r.X + 10, r.Bottom, r.X + 7, r.Bottom + 4); gp.AddLine(r.X + 7, r.Bottom + 4, r.X + 5, r.Bottom); gp.AddArc(r.X, r.Bottom - d, d, d, 90, 90); gp.CloseFigure(); g.DrawPath(p, gp); } }
          using (Pen p = new Pen(c, 1.4f)) { p.StartCap = p.EndCap = LineCap.Round; g.DrawLine(p, er.X + 6, er.Y + 7.5f, er.Right - 6, er.Y + 7.5f); g.DrawLine(p, er.X + 6, er.Y + 11f, er.Right - 6, er.Y + 11f); g.DrawLine(p, er.X + 6, er.Y + 14.5f, er.X + 12, er.Y + 14.5f); }
          if (events) using (SolidBrush b = new SolidBrush(c)) g.FillRectangle(b, er.X + 3, er.Bottom + 1, er.Width - 6, 2); }
        g.Restore(st);
    }
    /// <summary>監視項目 1 枠のイベント表示（v48）。グラフと同じ枠（見出し＝項目名＋現在値）に、その項目（Section 一致）のイベントと
    /// 全体イベント（工程切替など Section 空）をチャット形式で表示。新しいものが下。枠ごとに独立スクロール。</summary>
    void DrawEventPanel(Graphics g, Rectangle r, GraphCfg c, GraphState s, int idx)
    {
        Color panelBg = M.S.BgColor;
        if (s.Confirmed == St.SpecHi || s.Confirmed == St.SpecLo) panelBg = c.Alarm; else if (s.Confirmed == St.CtrlHi || s.Confirmed == St.CtrlLo) panelBg = c.Warn;
        using (GraphicsPath gp = Rounded(new RectangleF(r.X, r.Y, r.Width, r.Height), 5)) { using (SolidBrush b = new SolidBrush(A(panelBg))) g.FillPath(b, gp); using (Pen p = new Pen(Color.White, 1.5f)) g.DrawPath(p, gp); }
        string cap = c.Caption(M.S.Lang), unit = c.Unit();
        using (Font f = F(9f, FontStyle.Regular)) g.DrawString(cap + (unit != "" ? " [" + unit + "]" : ""), f, Brushes.White, r.X + 5, r.Y + 3);
        // 右上: 現在値（PV）と件数
        List<PvEvent> ev = new List<PvEvent>(); lock (EventLog.Items) foreach (PvEvent e in EventLog.Items) if (e.Section == c.Section || e.Section == "") ev.Add(e);
        using (Font f = F(7.5f, FontStyle.Regular)) using (SolidBrush b = new SolidBrush(Color.FromArgb(0xC0, 0xC0, 0xC0)))
        {
            string pvs = s.LastPv == null || !s.Valid ? "PV ---" : "PV " + s.LastPv.Value.ToString("0.0#") + unit; string cnt = ev.Count + Lx.T(" 件", " events", " 条");
            SizeF sz = g.MeasureString(pvs + "   " + cnt, f); g.DrawString(pvs + "   " + cnt, f, b, r.Right - 6 - sz.Width, r.Y + 5);
        }
        // 一覧領域（見出し 21px の下、枠内 6px 余白）
        Rectangle area = new Rectangle(r.X + 6, r.Y + 21, r.Width - 12, r.Height - 21 - 6);
        using (SolidBrush b = new SolidBrush(A(PlotBg))) g.FillRectangle(b, area);
        g.SetClip(area);
        int pad = 4, bw = area.Width - pad * 2 - 8;   // 右 8px はスクロールバー
        using (Font ft = F(6.5f, FontStyle.Regular)) using (Font fb = F(Math.Max(7f, M.S.CmtSize - 1), FontStyle.Regular))
        {
            if (ev.Count == 0)
            {
                using (SolidBrush b = new SolidBrush(Color.FromArgb(0xA0, 0xA0, 0xA0))) g.DrawString(Lx.T("イベントはまだありません（上下限超過・復帰・判定開始がここに表示されます）", "No events yet (limit violations, recoveries and judgement starts appear here)", "尚无事件（超限、恢复、判定开始将显示在这里）"), fb, b, new RectangleF(area.X + pad, area.Y + pad, bw, area.Height - pad * 2));
                g.ResetClip(); return;
            }
            int[] hs = new int[ev.Count]; int total = 0; int th = (int)Math.Ceiling(g.MeasureString("00:00", ft).Height);
            for (int i = 0; i < ev.Count; i++) { int bh = (int)Math.Ceiling(g.MeasureString(ev[i].Text, fb, bw - 14).Height); hs[i] = th + bh + 8 + 3; total += hs[i]; }
            evTotal[idx] = total; int vis = area.Height; int maxS = Math.Max(0, total - vis); if (evScroll[idx] > maxS) evScroll[idx] = maxS;
            int yb = area.Bottom - 2 + evScroll[idx];
            for (int i = ev.Count - 1; i >= 0; i--)
            {
                int top = yb - hs[i]; if (top > area.Bottom) { yb = top; continue; } if (yb < area.Y) break;
                PvEvent e = ev[i]; bool global = e.Section == "";
                Color col = e.Tone == 2 ? Color.FromArgb(0xFF, 0x52, 0x52) : e.Tone == 1 ? Color.FromArgb(0xFF, 0xC1, 0x07) : e.Tone == 3 ? Color.FromArgb(0x66, 0xE0, 0x7A) : Color.FromArgb(0x4F, 0xC3, 0xF7);
                using (SolidBrush b = new SolidBrush(Color.FromArgb(0xA8, 0xA8, 0xA8))) g.DrawString(e.Time.ToString("yyyy/MM/dd HH:mm:ss") + "  " + e.Proc + (e.LenAxis ? "  " + e.X.ToString("0.0") + "mm" : ""), ft, b, area.X + pad + 2, top);
                RectangleF bub = new RectangleF(area.X + pad, top + th + 1, bw, hs[i] - th - 4);
                using (GraphicsPath gp = Rounded(bub, 5)) { using (SolidBrush b = new SolidBrush(A(global ? Color.FromArgb(0x2A, 0x2A, 0x30) : Color.FromArgb(0x38, 0x38, 0x40)))) g.FillPath(b, gp); using (Pen p = new Pen(Color.FromArgb(0x5A, 0x5A, 0x64), 1f)) g.DrawPath(p, gp); }
                using (SolidBrush b = new SolidBrush(col)) g.FillRectangle(b, bub.X + 1, bub.Y + 3, 3, bub.Height - 6);
                using (SolidBrush b = new SolidBrush(global ? Color.FromArgb(0xC8, 0xC8, 0xC8) : Color.White)) g.DrawString(e.Text, fb, b, new RectangleF(bub.X + 9, bub.Y + 3, bw - 14, bub.Height - 4));
                yb = top;
            }
            if (total > vis)
            {
                Rectangle track = new Rectangle(area.Right - 6, area.Y + 2, 4, area.Height - 4); using (SolidBrush b = new SolidBrush(Color.FromArgb(0x44, 0x44, 0x4A))) g.FillRectangle(b, track);
                int kh = Math.Max(12, track.Height * vis / total); int ky = track.Bottom - kh - (int)((long)(track.Height - kh) * evScroll[idx] / Math.Max(1, maxS));
                using (SolidBrush b = new SolidBrush(Color.FromArgb(0xA0, 0xA0, 0xA8))) g.FillRectangle(b, track.X, ky, track.Width, kh);
                if (evScroll[idx] > 0) using (Font fs = F(6.5f, FontStyle.Regular)) using (SolidBrush b = new SolidBrush(Color.FromArgb(0x4F, 0xC3, 0xF7))) g.DrawString("▼ " + Lx.T("最新へ", "Latest", "最新"), fs, b, area.Right - 48, area.Bottom - 13);
            }
        }
        g.ResetClip();
    }
    /// <summary>工程追従モードのアイコン。自動: 2 本の循環矢印（Remoting 同期）＋「A」。手動: 人差し指の手＋「M」。</summary>
    static void DrawProcMode(Graphics g, Rectangle r, bool auto)
    {
        GraphicsState st = g.Save(); g.SmoothingMode = SmoothingMode.AntiAlias;
        float cx = r.X + r.Width / 2f, cy = r.Y + r.Height / 2f;
        if (auto)
        {   // 循環矢印（同期・追従）: 2 本の円弧＋矢尻、中央に A
            Color c = Color.FromArgb(0x4F, 0xC3, 0xF7);
            using (Pen p = new Pen(c, 2f)) { p.StartCap = LineCap.Round; p.EndCap = LineCap.Round; RectangleF a = new RectangleF(r.X + 3, r.Y + 3, r.Width - 6, r.Height - 6); g.DrawArc(p, a, 200, 140); g.DrawArc(p, a, 20, 140); }
            using (SolidBrush b = new SolidBrush(c))
            {
                float rr = (r.Width - 6) / 2f; PointF e1 = new PointF(cx + rr * (float)Math.Cos(-20 * Math.PI / 180), cy + rr * (float)Math.Sin(-20 * Math.PI / 180));
                g.FillPolygon(b, new PointF[] { new PointF(e1.X + 1.5f, e1.Y - 3.5f), new PointF(e1.X + 1.5f, e1.Y + 2.5f), new PointF(e1.X - 3.5f, e1.Y + 0.5f) });
                PointF e2 = new PointF(cx + rr * (float)Math.Cos(160 * Math.PI / 180), cy + rr * (float)Math.Sin(160 * Math.PI / 180));
                g.FillPolygon(b, new PointF[] { new PointF(e2.X - 1.5f, e2.Y + 3.5f), new PointF(e2.X - 1.5f, e2.Y - 2.5f), new PointF(e2.X + 3.5f, e2.Y - 0.5f) });
            }
            using (Font f = new Font("Segoe UI", 8.5f, FontStyle.Bold, GraphicsUnit.Point)) { StringFormat sf = new StringFormat(); sf.Alignment = StringAlignment.Center; sf.LineAlignment = StringAlignment.Center; g.DrawString("A", f, Brushes.White, new RectangleF(r.X, r.Y + 0.5f, r.Width, r.Height), sf); }
        }
        else
        {   // 手（人差し指で選ぶ）: 琥珀色。掌＋指 4 本＋親指、右下に M
            Color c = Color.FromArgb(0xFF, 0xC1, 0x07);
            using (SolidBrush b = new SolidBrush(c)) using (Pen p = new Pen(c, 1.2f))
            {
                RectangleF palm = new RectangleF(r.X + 6, r.Y + 10, 10, 8); g.FillEllipse(b, palm);
                g.FillRectangle(b, r.X + 9f, r.Y + 2f, 3f, 11f);      // 人差し指（立てる）
                g.FillRectangle(b, r.X + 12.5f, r.Y + 7f, 2.6f, 6f);  // 中指
                g.FillRectangle(b, r.X + 15.2f, r.Y + 8.5f, 2.4f, 5f);// 薬指
                g.FillRectangle(b, r.X + 5.2f, r.Y + 9.5f, 3.6f, 3f); // 親指
            }
            using (Font f = new Font("Segoe UI", 7f, FontStyle.Bold, GraphicsUnit.Point)) using (SolidBrush b = new SolidBrush(Color.FromArgb(0x33, 0x33, 0x33))) g.DrawString("M", f, Brushes.White, r.Right - 10, r.Bottom - 11);
        }
        g.Restore(st);
    }
    static void DrawGearSolid(Graphics g, Rectangle r)
    {
        // 8枚歯の歯車を白で塗りつぶす（内部も白）。外径 r.Width、歯の高さ 15%
        float cx = r.X + r.Width / 2f, cy = r.Y + r.Height / 2f, ro = r.Width / 2f - 1f, ri = ro * 0.72f;
        const int teeth = 8; PointF[] pts = new PointF[teeth * 4];
        for (int i = 0; i < teeth; i++)
        {
            double a0 = i * 2 * Math.PI / teeth, half = Math.PI / teeth, tw = half * 0.5;   // 歯の幅 = ピッチの 50%
            pts[i * 4 + 0] = new PointF(cx + (float)(ri * Math.Cos(a0 - half)), cy + (float)(ri * Math.Sin(a0 - half)));
            pts[i * 4 + 1] = new PointF(cx + (float)(ro * Math.Cos(a0 - tw)), cy + (float)(ro * Math.Sin(a0 - tw)));
            pts[i * 4 + 2] = new PointF(cx + (float)(ro * Math.Cos(a0 + tw)), cy + (float)(ro * Math.Sin(a0 + tw)));
            pts[i * 4 + 3] = new PointF(cx + (float)(ri * Math.Cos(a0 + half)), cy + (float)(ri * Math.Sin(a0 + half)));
        }
        using (GraphicsPath gp = new GraphicsPath()) { gp.AddPolygon(pts); g.FillPath(Brushes.White, gp); using (Pen p = new Pen(Color.White, 1f)) { p.LineJoin = LineJoin.Round; g.DrawPath(p, gp); } }
    }
    static void DrawGearFallback(Graphics g, Rectangle r) { using (Pen p = new Pen(Color.White, 2f)) { g.DrawEllipse(p, r.X + 4, r.Y + 4, r.Width - 8, r.Height - 8); g.DrawEllipse(p, r.X + 8, r.Y + 8, r.Width - 16, r.Height - 16); } }
    static void DrawCircleArrow(Graphics g, Rectangle r, bool up)
    {
        using (SolidBrush b = new SolidBrush(Color.White)) g.FillEllipse(b, r.X + 1, r.Y + 1, r.Width - 2, r.Height - 2);
        using (SolidBrush b = new SolidBrush(Color.FromArgb(0x4D, 0x4D, 0x4D)))
        {
            float cx = r.X + r.Width / 2f, cy = r.Y + r.Height / 2f;
            PointF[] tri = up ? new PointF[] { new PointF(cx, cy - 5), new PointF(cx - 6, cy + 4), new PointF(cx + 6, cy + 4) } : new PointF[] { new PointF(cx, cy + 5), new PointF(cx - 6, cy - 4), new PointF(cx + 6, cy - 4) };
            g.FillPolygon(b, tri);
        }
    }

    void DrawGraph(Graphics g, Rectangle r, GraphCfg c, GraphState s)
    {
        Color panelBg = M.S.BgColor, plotBg = PlotBg;
        if (s.Confirmed == St.SpecHi || s.Confirmed == St.SpecLo) { panelBg = c.Alarm; plotBg = Mix(c.Alarm, Color.Black, 0.25); }
        else if (s.Confirmed == St.CtrlHi || s.Confirmed == St.CtrlLo) { panelBg = c.Warn; plotBg = Mix(c.Warn, Color.Black, 0.25); }
        using (GraphicsPath gp = Rounded(new RectangleF(r.X, r.Y, r.Width, r.Height), 5))
        {
            using (SolidBrush b = new SolidBrush(A(panelBg))) g.FillPath(b, gp);
            using (Pen p = new Pen(Color.White, 1.5f)) g.DrawPath(p, gp);
        }
        string cap = c.Caption(M.S.Lang), unit = c.Unit();
        using (Font f = F(9f, FontStyle.Regular)) g.DrawString(cap + (unit != "" ? " [" + unit + "]" : ""), f, Brushes.White, r.X + 5, r.Y + 3);
        // プロット領域（右に値ラベル列 62px、下に X 軸ラベル 32px）
        Rectangle pr = new Rectangle(r.X + 6, r.Y + 21, r.Width - 6 - 64, r.Height - 21 - 33);
        using (SolidBrush b = new SolidBrush(A(plotBg))) g.FillRectangle(b, pr);
        // 偏差モード: 限界線は SV に追従する（SV が無ければ最後の SV、それも無ければ 0 基準）
        double svRef = s.Sv.Count > 0 && !double.IsNaN(s.Sv[s.Sv.Count - 1]) ? s.Sv[s.Sv.Count - 1] : 0;
        double eUsl = c.EUsl(svRef), eUcl = c.EUcl(svRef), eLcl = c.ELcl(svRef), eLsl = c.ELsl(svRef);
        double span = eUsl - eLsl, y0 = eLsl - 0.3 * span, y1 = eUsl + 0.3 * span;
        // ---- X 軸範囲 ----
        // 結晶長さ軸: 0〜設定最大（超過時は目盛単位で伸ばす）。時間軸: 0〜TMax[分] を左端から描き、超過したら最新が右端に来るようスクロール
        bool lenAxis = M.LengthAxis; double x0 = 0, x1, xs;
        if (lenAxis)
        {
            double curL = s.X.Count > 0 ? s.X[s.X.Count - 1] : 0;
            x1 = M.S.XMaxNow(M.Procs[M.Proc], curL); xs = M.S.SpanFor(x1);   // v41: 共通／工程別／自動拡張（XStep 刻み）
        }
        else
        {
            double tmax = M.S.TMax, el = M.ElapsedMin; xs = M.S.TSpanFor(tmax);
            double binW = tmax / Math.Max(1, pr.Width);
            if (el > tmax) { x0 = Math.Floor((el - tmax) / binW) * binW; }   // ビン幅単位でスクロール（毎秒の再集約を 1 ビン進むときだけに抑える）
            x1 = x0 + tmax;
        }
        s.Bins.Ensure(pr.Width, x0, x1, s.X, s.Pv, s.Sv);   // プロット幅 1px = 1 ビン。範囲・幅が変わったときだけ生データから再集約
        TrendBins bins = s.Bins;
        if (M.S.AutoY && bins.Min <= bins.Max) { double mn = Math.Min(bins.Min, eLsl), mxv = Math.Max(bins.Max, eUsl); double pad = (mxv - mn) * 0.15; y0 = mn - pad; y1 = mxv + pad; }
        Func<double, float> X = delegate(double v) { return (float)(pr.X + (v - x0) / (x1 - x0) * pr.Width); };
        Func<double, float> Y = delegate(double v) { return (float)(pr.Bottom - (v - y0) / (y1 - y0) * pr.Height); };
        // 横グリッド（白・細）
        using (Pen gp = new Pen(Color.FromArgb(0xB0, 0xB0, 0xB0), 1f)) for (int i = 1; i < 4; i++) { float yy = pr.Y + pr.Height * i / 4f; g.DrawLine(gp, pr.X, yy, pr.Right, yy); }
        // X 軸ラベル（結晶長さ mm または経過分・縦書き）。目盛は xs の倍数で範囲内のもの
        using (Font f = F(6f, FontStyle.Regular)) using (SolidBrush tb = new SolidBrush(Color.White))
        {
            int ticks = (int)Math.Round((x1 - x0) / xs); int step = Math.Max(1, (int)Math.Ceiling(ticks / Math.Max(1.0, pr.Width / 11.0)));
            double first = Math.Ceiling(x0 / xs) * xs; int n = 0;
            for (double v = first; v <= x1 + 1e-9; v += xs, n++)
            {
                if (n % step != 0) continue;
                float x = X(v); string tx = v.ToString("0"); SizeF sz = g.MeasureString(tx, f);
                GraphicsState st = g.Save(); g.TranslateTransform(x + sz.Height / 2, pr.Bottom + 2); g.RotateTransform(90); g.DrawString(tx, f, tb, 0, 0); g.Restore(st);
            }
            string ax = lenAxis ? "mm" : "min"; SizeF asz = g.MeasureString(ax, f); g.DrawString(ax, f, tb, pr.Right - asz.Width, pr.Bottom + 20);
        }
        // 基準線 + PV/SV
        g.SetClip(pr);
        if (!c.DevMode || bins.Count == 0)
        {
            using (Pen p = new Pen(ColUsl, 2f)) { g.DrawLine(p, pr.X, Y(eUsl), pr.Right, Y(eUsl)); g.DrawLine(p, pr.X, Y(eLsl), pr.Right, Y(eLsl)); }
            using (Pen p = new Pen(ColUcl, 2f)) { g.DrawLine(p, pr.X, Y(eUcl), pr.Right, Y(eUcl)); g.DrawLine(p, pr.X, Y(eLcl), pr.Right, Y(eLcl)); }
        }
        else
        {   // 偏差モード: 各ビンの SV に偏差を足した折れ線を描く（SV が変われば限界線も動く）
            double[] dev = { c.Usl, c.Ucl, c.Lcl, c.Lsl }; Color[] dc = { ColUsl, ColUcl, ColUcl, ColUsl };
            for (int k = 0; k < 4; k++)
            {
                List<PointF> ln = new List<PointF>(bins.Count); int gp = 0;
                for (int i = 0; i < bins.Count; i++)
                {
                    TrendBins.Bin b = bins.B[i];
                    if (b.N == 0 || double.IsNaN(b.SvLast)) { if (++gp > 3 && ln.Count >= 2) { using (Pen p = new Pen(dc[k], 2f)) g.DrawLines(p, ln.ToArray()); ln.Clear(); } continue; }
                    gp = 0; ln.Add(new PointF(X(bins.Xc(i)), Y(b.SvLast + dev[k])));
                }
                if (ln.Count >= 2) using (Pen p = new Pen(dc[k], 2f)) g.DrawLines(p, ln.ToArray());
                else if (ln.Count == 1) using (Pen p = new Pen(dc[k], 2f)) g.DrawLine(p, ln[0].X - 2, ln[0].Y, ln[0].X + 2, ln[0].Y);
            }
        }
        bool valid = M.DataOk && s.Valid && s.Pv.Count > 0;
        double lastPv = s.Pv.Count > 0 ? s.Pv[s.Pv.Count - 1] : double.NaN, lastSv = s.Sv.Count > 0 ? s.Sv[s.Sv.Count - 1] : double.NaN;
        if (bins.Count > 0 && s.Pv.Count > 0)
        {
            // ビンごとに min〜max の包絡線（帯）＋ last 折れ線。データの無いビン（欠落）で線を切る
            List<PointF> env = new List<PointF>(bins.Count * 2), svl = new List<PointF>(bins.Count), pvl = new List<PointF>(bins.Count);
            List<PointF> back = new List<PointF>(bins.Count);
            Action flush = delegate
            {
                if (env.Count + back.Count >= 3) { List<PointF> poly = new List<PointF>(env); back.Reverse(); poly.AddRange(back); using (SolidBrush b = new SolidBrush(Color.FromArgb(90, ColPv))) g.FillPolygon(b, poly.ToArray()); }
                if (svl.Count >= 2) using (Pen p = new Pen(ColSv, 1.2f)) g.DrawLines(p, svl.ToArray()); else if (svl.Count == 1) using (Pen p = new Pen(ColSv, 1.2f)) g.DrawLine(p, svl[0].X - 1, svl[0].Y, svl[0].X + 1, svl[0].Y);
                if (pvl.Count >= 2) using (Pen p = new Pen(ColPv, 2f)) { p.DashStyle = DashStyle.Dot; g.DrawLines(p, pvl.ToArray()); } else if (pvl.Count == 1) using (Pen p = new Pen(ColPv, 2f)) g.DrawLine(p, pvl[0].X - 1, pvl[0].Y, pvl[0].X + 1, pvl[0].Y);
                env.Clear(); back.Clear(); svl.Clear(); pvl.Clear();
            };
            int gap = 0;
            for (int i = 0; i < bins.Count; i++)
            {
                TrendBins.Bin b = bins.B[i];
                if (b.N == 0) { if (++gap > 3) flush(); continue; }   // 3 ビン以内の空きは繋ぐ（成長が遅く 1 px に達しない区間を途切れさせない）
                gap = 0; float x = X(bins.Xc(i));
                env.Add(new PointF(x, Y(b.Max))); back.Add(new PointF(x, Y(b.Min)));
                pvl.Add(new PointF(x, Y(b.Last))); if (!double.IsNaN(b.SvLast)) svl.Add(new PointF(x, Y(b.SvLast)));
            }
            flush();
        }
        else if (valid) using (Pen p = new Pen(ColSv, 1.2f)) g.DrawLine(p, pr.X, Y(lastSv), pr.Right, Y(lastSv));
        g.ResetClip();
        if (valid && s.Confirmed == St.Skip) using (Font f = F(8, FontStyle.Bold)) using (SolidBrush bb = new SolidBrush(Color.FromArgb(150, 40, 40, 48))) using (SolidBrush tb = new SolidBrush(Color.FromArgb(230, 230, 230)))
        {   // 判定対象外（制御モード条件不成立）: プロット右上にバッジ
            string sl = M.SkipText(c); SizeF sz = g.MeasureString(sl, f); RectangleF br = new RectangleF(pr.Right - sz.Width - 10, pr.Y + 3, sz.Width + 8, sz.Height + 2);
            g.FillRectangle(bb, br); g.DrawString(sl, f, tb, br.X + 4, br.Y + 1);
        }
        if (!valid) using (Font f = F(16, FontStyle.Bold)) { StringFormat sf = new StringFormat(); sf.Alignment = StringAlignment.Center; sf.LineAlignment = StringAlignment.Center; g.DrawString("---", f, new SolidBrush(Color.FromArgb(220, 255, 255, 255)), pr, sf); }
        // 右側ラベル: 式样図と同じ固定位置（上から USL / UCL / PV / SV / LCL / LSL を等間隔。値で位置は動かない）
        string fmt = span < 2 ? "0.00" : span < 20 ? "0.0" : "0";
        string[] ltxt = { "USL " + eUsl.ToString(fmt), "UCL " + eUcl.ToString(fmt), "PV " + (valid ? lastPv.ToString(fmt) : "---"), "SV " + (valid && !double.IsNaN(lastSv) ? lastSv.ToString(fmt) : "---"), "LCL " + eLcl.ToString(fmt), "LSL " + eLsl.ToString(fmt) };
        Color[] lcol = { ColUsl, ColUcl, ColPv, ColSv, ColUcl, ColUsl };
        float lstep = (pr.Height + 10) / 6f;
        using (Font f = F(7f, FontStyle.Bold))
            for (int i = 0; i < 6; i++) using (SolidBrush b = new SolidBrush(lcol[i])) g.DrawString(ltxt[i], f, b, pr.Right + 3, pr.Y - 5 + lstep * i + (lstep - 11) / 2);
    }
    static Color Mix(Color a, Color b, double t) { return Color.FromArgb((int)(a.R + (b.R - a.R) * t), (int)(a.G + (b.G - a.G) * t), (int)(a.B + (b.B - a.B) * t)); }
}

public class PullerViewForm : Form
{
    public Surface Surf;
    public int OffX = 300, OffY = 67;   // 既定位置: 式样 r3「ウィンドウデフォルト位置」の図から算出（frmAutoStatus 左上基準、1280×1024）
    public Form Anchor0;
    bool layered; Bitmap bmp;
    [DllImport("user32.dll", SetLastError = true)] static extern bool UpdateLayeredWindow(IntPtr hwnd, IntPtr hdcDst, ref POINT pptDst, ref SIZE psize, IntPtr hdcSrc, ref POINT pptSrc, int crKey, ref BLENDFUNCTION pblend, int dwFlags);
    [DllImport("user32.dll")] static extern IntPtr GetDC(IntPtr hWnd);
    [DllImport("user32.dll")] static extern int ReleaseDC(IntPtr hWnd, IntPtr hDC);
    [DllImport("gdi32.dll")] static extern IntPtr CreateCompatibleDC(IntPtr hDC);
    [DllImport("gdi32.dll")] static extern bool DeleteDC(IntPtr hdc);
    [DllImport("gdi32.dll")] static extern IntPtr SelectObject(IntPtr hDC, IntPtr hObject);
    [DllImport("gdi32.dll")] static extern bool DeleteObject(IntPtr hObject);
    [StructLayout(LayoutKind.Sequential)] struct POINT { public int x, y; public POINT(int a, int b) { x = a; y = b; } }
    [StructLayout(LayoutKind.Sequential)] struct SIZE { public int cx, cy; public SIZE(int a, int b) { cx = a; cy = b; } }
    [StructLayout(LayoutKind.Sequential)] struct BLENDFUNCTION { public byte BlendOp, BlendFlags, SourceConstantAlpha, AlphaFormat; }

    public bool IsLayered { get { return layered; } }
    public PullerViewForm()
    {
        Surf = new Surface(this);
        layered = Environment.OSVersion.Platform == PlatformID.Win32NT && Array.IndexOf(Environment.GetCommandLineArgs(), "--no-layered") < 0;   // Windows: 背景のみ透過（UpdateLayeredWindow）。mono/Linux: 通常描画
        FormBorderStyle = FormBorderStyle.None; StartPosition = FormStartPosition.Manual; ShowInTaskbar = false; TopMost = true;
        Text = "PullerView"; ClientSize = new Size(Surface.CurW, Surface.TotalHeight());
        Surf.ProcModeClicked += ShowProcModeMenu;
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        Surf.Moved += delegate
        {
            Point c = Clamp(Location); if (c != Location) { M.Log("PullerView 位置補正: 画面外 (" + Left + ", " + Top + ") → (" + c.X + ", " + c.Y + ")"); Location = c; }   // v45: 画面外へ置かれたら作業領域内へ戻す
            if (Anchor0 != null) { OffX = Left - Anchor0.Left; OffY = Top - Anchor0.Top; }
            else if (AnchorRect.Width > 0) { OffX = Left - AnchorRect.Left; OffY = Top - AnchorRect.Top; }
            else return;
            M.Log("PullerView 位置: frmAutoStatus 左上から (" + OffX + ", " + OffY + ")"); M.S.PosX = OffX; M.S.PosY = OffY; M.S.Save();   // 位置は PullerView.ini に保存
        };
    }
    protected override CreateParams CreateParams { get { CreateParams cp = base.CreateParams; if (layered) cp.ExStyle |= 0x80000; return cp; } }   // WS_EX_LAYERED
    protected override void OnMouseDown(MouseEventArgs e) { Surf.OnMouseDown(e); }
    protected override void OnMouseWheel(MouseEventArgs e) { base.OnMouseWheel(e); Surf.OnMouseWheel(e); }
    protected override void OnMouseMove(MouseEventArgs e) { Surf.OnMouseMove(e); }
    protected override void OnMouseUp(MouseEventArgs e) { Surf.OnMouseUp(e); }
    protected override void OnMouseDoubleClick(MouseEventArgs e) { Surf.OnMouseDoubleClick(e); }
    protected override void OnMouseLeave(EventArgs e) { Surf.OnMouseLeave(e); }
    protected override void OnPaint(PaintEventArgs e) { if (!layered) Surf.Render(e.Graphics, ClientSize.Height, false); }

    /// <summary>工程切替時のキャプチャ: アイコン化／最小化中／イベントログ表示中でも最大化状態の全グラフを描画し、Log フォルダへ JPG 保存（v44、v51 でイベントログ表示中もグラフを保存）。
    /// ファイル名 PV_yyyyMMdd_HHmm_&lt;工程&gt;.jpg。擬似データ中・データ無しのときは保存しない。</summary>
    public void SaveCapture(string procName)
    {
        if (M.Sim) return; bool any = false; foreach (GraphState s in M.Slots) if (s.X.Count > 0) any = true; if (!any) return;
        bool ic = M.IconMode, mx = M.Maximized, ve = M.ViewEvents; M.IconMode = false; M.Maximized = true; M.ViewEvents = false;   // v51: イベントログ表示中でも必ずグラフを保存
        try
        {
            int h = Surface.TotalHeight(), w = Surface.CurW;
            using (Bitmap b = new Bitmap(w, h, PixelFormat.Format24bppRgb))
            {
                using (Graphics g = Graphics.FromImage(b)) { g.Clear(Color.Black); Surf.Render(g, h, false); }
                string dir = DataLog.Folder; System.IO.Directory.CreateDirectory(dir);
                string f = System.IO.Path.Combine(dir, "PV_" + DateTime.Now.ToString("yyyyMMdd_HHmm") + "_" + procName + ".jpg"); int k = 1;
                while (System.IO.File.Exists(f)) { f = System.IO.Path.Combine(dir, "PV_" + DateTime.Now.ToString("yyyyMMdd_HHmm") + "_" + procName + "_" + k + ".jpg"); k++; }
                ImageCodecInfo codec = null; foreach (ImageCodecInfo ci in ImageCodecInfo.GetImageEncoders()) if (ci.MimeType == "image/jpeg") codec = ci;
                if (codec != null) { using (EncoderParameters ep = new EncoderParameters(1)) { ep.Param[0] = new EncoderParameter(System.Drawing.Imaging.Encoder.Quality, 90L); b.Save(f, codec, ep); } }
                else b.Save(f, ImageFormat.Jpeg);
                M.Log("工程切替キャプチャ保存: " + System.IO.Path.GetFileName(f) + " (" + w + "x" + h + ")");
            }
        }
        catch (Exception ex) { M.Log("工程切替キャプチャ失敗: " + ex.Message); }
        finally { M.IconMode = ic; M.Maximized = mx; M.ViewEvents = ve; }
    }
    public Bitmap RenderBitmap()
    {
        int h = Surface.TotalHeight();
        Bitmap b = new Bitmap(Surface.CurW, h, PixelFormat.Format32bppArgb);
        using (Graphics g = Graphics.FromImage(b)) Surf.Render(g, h, true);
        return b;
    }
    public bool Closing;
    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        base.OnFormClosing(e); if (e.Cancel) return;
        Closing = true; Surf.StopTimer();                 // 以後は描画しない（破棄済みハンドルへの UpdateLayeredWindow を防ぐ）
    }
    protected override void Dispose(bool disposing)
    {
        if (disposing) { Closing = true; Surf.StopTimer(); try { if (bmp != null) { bmp.Dispose(); bmp = null; } if (baseBmp != null) { baseBmp.Dispose(); baseBmp = null; } FreeSurf(); if (ulwMem != IntPtr.Zero) { Marshal.FreeHGlobal(ulwMem); ulwMem = IntPtr.Zero; } } catch (Exception) { } }
        base.Dispose(disposing);
    }
    // V2-v20: 描画の負荷を下げる。全体の絵（baseBmp。コメント行の文字を除く）は内容が変わったときと 0.5 秒ごとにだけ作り直し、
    //         コメントのスクロール（40 ms ごと）では、その絵を複写して文字だけを描く。
    Bitmap baseBmp; DateTime baseAt = DateTime.MinValue; const int BaseMaxAgeMs = 1000;
    [DllImport("user32.dll", SetLastError = true)] static extern bool UpdateLayeredWindowIndirect(IntPtr hwnd, ref ULWINFO info);
    [DllImport("gdi32.dll")] static extern bool BitBlt(IntPtr hdc, int x, int y, int cx, int cy, IntPtr hdcSrc, int x1, int y1, int rop);
    [StructLayout(LayoutKind.Sequential)] struct ULWINFO { public int cbSize; public IntPtr hdcDst, pptDst, psize, hdcSrc, pptSrc; public int crKey; public IntPtr pblend; public int dwFlags; public IntPtr prcDirty; }
    IntPtr surfDc, surfBmp, surfOld, ulwMem; int surfW, surfH; bool partialOk = true, partialLogged;
    void FreeSurf() { if (surfDc != IntPtr.Zero) { SelectObject(surfDc, surfOld); DeleteObject(surfBmp); DeleteDC(surfDc); surfDc = surfBmp = surfOld = IntPtr.Zero; } }
    /// <summary>コメント行の範囲だけを描き直して画面へ送る（V2-v29）。使えない環境では false を返し、以後は全面描画にする。</summary>
    bool DrawCmtPartial()
    {
        Rectangle r = Rectangle.Intersect(Surf.CmtRect, new Rectangle(0, 0, surfW, surfH)); if (r.Width <= 0 || r.Height <= 0) return false;
        IntPtr screenDc = IntPtr.Zero, tmpDc = IntPtr.Zero, hSmall = IntPtr.Zero, old = IntPtr.Zero; bool ok = false; string why = "";
        try
        {
            using (Bitmap small = baseBmp.Clone(r, PixelFormat.Format32bppArgb))
            {
                using (Graphics g = Graphics.FromImage(small)) { g.SmoothingMode = SmoothingMode.AntiAlias; g.TextRenderingHint = M.TextHint(true); g.TranslateTransform(-r.X, -r.Y); Surf.DrawCmtText(g, Surf.CmtRect); }
                hSmall = small.GetHbitmap(Color.FromArgb(0));
            }
            screenDc = GetDC(IntPtr.Zero); tmpDc = CreateCompatibleDC(screenDc); old = SelectObject(tmpDc, hSmall);
            if (BitBlt(surfDc, r.X, r.Y, r.Width, r.Height, tmpDc, 0, 0, 0x00CC0020))   // SRCCOPY（アルファも写す）
            {
                if (ulwMem == IntPtr.Zero) ulwMem = Marshal.AllocHGlobal(48);
                Marshal.WriteInt32(ulwMem, 0, Left); Marshal.WriteInt32(ulwMem, 4, Top); Marshal.WriteInt32(ulwMem, 8, surfW); Marshal.WriteInt32(ulwMem, 12, surfH); Marshal.WriteInt32(ulwMem, 16, 0); Marshal.WriteInt32(ulwMem, 20, 0);
                Marshal.WriteByte(ulwMem, 24, 0); Marshal.WriteByte(ulwMem, 25, 0); Marshal.WriteByte(ulwMem, 26, (byte)(M.S.BgOnly ? 255 : (int)Math.Round(255 * M.S.OpacityPct / 100.0))); Marshal.WriteByte(ulwMem, 27, 1);
                Marshal.WriteInt32(ulwMem, 28, r.Left); Marshal.WriteInt32(ulwMem, 32, r.Top); Marshal.WriteInt32(ulwMem, 36, r.Right); Marshal.WriteInt32(ulwMem, 40, r.Bottom);
                ULWINFO u = new ULWINFO(); u.cbSize = Marshal.SizeOf(typeof(ULWINFO)); u.hdcDst = screenDc; u.pptDst = ulwMem; u.psize = IntPtr.Add(ulwMem, 8); u.hdcSrc = surfDc; u.pptSrc = IntPtr.Add(ulwMem, 16); u.pblend = IntPtr.Add(ulwMem, 24); u.dwFlags = 2; u.prcDirty = IntPtr.Add(ulwMem, 28);
                ok = UpdateLayeredWindowIndirect(Handle, ref u); if (!ok) why = "UpdateLayeredWindowIndirect error " + Marshal.GetLastWin32Error();
            }
            else why = "BitBlt";
        }
        catch (Exception ex) { ok = false; why = ex.GetType().Name + " " + ex.Message; }
        finally { if (tmpDc != IntPtr.Zero) { SelectObject(tmpDc, old); DeleteDC(tmpDc); } if (hSmall != IntPtr.Zero) DeleteObject(hSmall); if (screenDc != IntPtr.Zero) ReleaseDC(IntPtr.Zero, screenDc); }
        if (!ok) { partialOk = false; M.Log("コメント行の部分描画が使えないため、全面描画に切り替えました（" + why + "）"); }
        else if (!partialLogged) { partialLogged = true; M.Log("コメント行の部分描画: 有効（" + r.Width + "x" + r.Height + "）"); }
        return ok;
    }
    public void Redraw() { Draw(true); }
    public void RedrawScroll() { Draw(false); }
    void Draw(bool full)
    {
        if (Closing || IsDisposed || !Visible || !IsHandleCreated) return;
        if (!layered) { Invalidate(); return; }
        try
        {
            long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
            int h = Surface.TotalHeight(); bool remake = full || baseBmp == null || baseBmp.Width != Surface.CurW || baseBmp.Height != h || (DateTime.Now - baseAt).TotalMilliseconds >= BaseMaxAgeMs || baseAt > DateTime.Now;
            if (remake)
            {
                if (baseBmp != null) { baseBmp.Dispose(); baseBmp = null; }
                Surf.SkipCmtText = true; try { baseBmp = RenderBitmap(); } finally { Surf.SkipCmtText = false; }
                baseAt = DateTime.Now; Perf.Add(6, (System.Diagnostics.Stopwatch.GetTimestamp() - t0) * 1000.0 / System.Diagnostics.Stopwatch.Frequency);
            }
            if (!remake && partialOk && M.S.CmtPartial && surfDc != IntPtr.Zero && surfW == baseBmp.Width && surfH == baseBmp.Height && DrawCmtPartial()) { Perf.Add(1, (System.Diagnostics.Stopwatch.GetTimestamp() - t0) * 1000.0 / System.Diagnostics.Stopwatch.Frequency); return; }   // V2-v29
            if (bmp != null) bmp.Dispose(); bmp = baseBmp.Clone(new Rectangle(0, 0, baseBmp.Width, baseBmp.Height), PixelFormat.Format32bppArgb);
            if (!Surf.CmtRect.IsEmpty) using (Graphics g = Graphics.FromImage(bmp)) { g.SmoothingMode = SmoothingMode.AntiAlias; g.TextRenderingHint = M.TextHint(true); Surf.DrawCmtText(g, Surf.CmtRect); }
            // V2-v29: 画面へ送った絵（surfDc）を次の全面描画まで持っておき、コメントのスクロールではコメント行だけ書き換える
            FreeSurf(); IntPtr screenDc = GetDC(IntPtr.Zero);
            try
            {
                surfDc = CreateCompatibleDC(screenDc); surfBmp = bmp.GetHbitmap(Color.FromArgb(0)); surfOld = SelectObject(surfDc, surfBmp); surfW = bmp.Width; surfH = bmp.Height;
                SIZE size = new SIZE(bmp.Width, bmp.Height); POINT src = new POINT(0, 0), dst = new POINT(Left, Top);
                BLENDFUNCTION bf = new BLENDFUNCTION(); bf.BlendOp = 0; bf.BlendFlags = 0; bf.AlphaFormat = 1; bf.SourceConstantAlpha = (byte)(M.S.BgOnly ? 255 : (int)Math.Round(255 * M.S.OpacityPct / 100.0));
                UpdateLayeredWindow(Handle, screenDc, ref dst, ref size, surfDc, ref src, 0, ref bf, 2);   // ULW_ALPHA
            }
            finally { ReleaseDC(IntPtr.Zero, screenDc); }
            Perf.Add(remake ? 0 : 1, (System.Diagnostics.Stopwatch.GetTimestamp() - t0) * 1000.0 / System.Diagnostics.Stopwatch.Frequency);
        }
        catch (Exception ex) { layered = false; M.Log("透過描画に失敗したため通常描画へ切替: " + ex.Message); RecreateHandle(); Invalidate(); }
    }
    public Rectangle AnchorRect;   // 実運用: 外部ウィンドウ（VB_FERROTEC.exe の frmAutoStatus）の画面座標
    /// <summary>画面外（マイナス座標・右下はみ出し）に出ないよう、最寄りのモニタの作業領域内へ位置を補正する（v45）。
    /// 幅はウィンドウ全体、縦は少なくともタイトル行が見える位置まで戻す。</summary>
    public static Point ClampToScreen(Point p, int w, int h)
    {
        Rectangle wa; try { wa = Screen.GetWorkingArea(new Rectangle(p, new Size(Math.Max(1, w), Math.Max(1, h)))); } catch (Exception) { wa = Screen.PrimaryScreen.WorkingArea; }
        int x = p.X, y = p.Y;
        if (x + w > wa.Right) x = wa.Right - w; if (x < wa.Left) x = wa.Left;
        if (y + Surface.TitleH > wa.Bottom) y = wa.Bottom - h; if (y < wa.Top) y = wa.Top;
        return new Point(x, y);
    }
    Point Clamp(Point p) { return ClampToScreen(p, Math.Max(Width, Surface.CurW), Math.Max(Height, Surface.TotalHeight())); }
    public void FollowAnchor()
    {
        if (Surf.Dragging) return;
        Point p;
        if (Anchor0 != null) { if (!Anchor0.Visible) return; p = new Point(Anchor0.Left + OffX, Anchor0.Top + OffY); }
        else if (AnchorRect.Width > 0) p = new Point(AnchorRect.Left + OffX, AnchorRect.Top + OffY);
        else return;
        p = Clamp(p); if (Location != p) Location = p;
    }
    public event Action SettingsRequested;
    protected override void OnMouseClick(MouseEventArgs e)
    {
        if (e.Button != MouseButtons.Right) return;
        ContextMenuStrip m = new ContextMenuStrip();
        m.Items.Add(Lx.T("設定...", "Settings...", "设置..."), null, delegate { if (SettingsRequested != null) SettingsRequested(); });
        if (M.IconMode) m.Items.Add(Lx.T("ウィンドウ表示", "Show window", "显示窗口"), null, delegate { M.RestoreFromIcon(); });
        else { m.Items.Add(M.Maximized ? Lx.T("最小化", "Minimize", "最小化") : Lx.T("最大化", "Maximize", "最大化"), null, delegate { M.Maximized = !M.Maximized; M.Fire(); }); m.Items.Add(Lx.T("アイコン表示", "Iconify", "图标显示"), null, delegate { M.EnterIcon("メニュー"); }); }
        m.Items.Add(new ToolStripSeparator());
        ToolStripMenuItem pm = new ToolStripMenuItem(Lx.T("工程追従", "Process tracking", "工序跟随")); BuildProcModeItems(pm.DropDownItems); m.Items.Add(pm);
        m.Items.Add(new ToolStripSeparator());
        m.Items.Add(Lx.T("PullerView を終了", "Exit PullerView", "退出 PullerView"), null, delegate { if (MessageBox.Show(Lx.T("PullerView を終了しますか？", "Exit PullerView?", "是否退出 PullerView？"), "PullerView", MessageBoxButtons.OKCancel, MessageBoxIcon.Question) == DialogResult.OK) BeginInvoke(new Action(delegate { Close(); })); });
        m.Show(this, e.Location);
    }
    protected override void OnLocationChanged(EventArgs e) { base.OnLocationChanged(e); Redraw(); }
    /// <summary>工程追従アイコンのクリック: 自動／手動（13 工程から選択）のメニューを出す。</summary>
    void ShowProcModeMenu()
    {
        ContextMenuStrip m = new ContextMenuStrip(); BuildProcModeItems(m.Items);
        m.Show(this, new Point(Surf.ProcModeRect.X, Surf.ProcModeRect.Bottom + 2));
    }
    void BuildProcModeItems(ToolStripItemCollection items)
    {
        ToolStripMenuItem a = new ToolStripMenuItem(Lx.T("自動（Remoting の工程に追従）", "Auto (follow Remoting process)", "自动（跟随 Remoting 工序）")); a.Checked = M.ProcAuto; a.Click += delegate { M.SetProcMode(true, -1); }; items.Add(a);
        ToolStripMenuItem mm = new ToolStripMenuItem(Lx.T("手動（工程を固定）", "Manual (fix process)", "手动（固定工序）")); mm.Checked = !M.ProcAuto;
        for (int i = 0; i < M.Procs.Length; i++)
        {
            int ix = i; ToolStripMenuItem it = new ToolStripMenuItem(M.Procs[i] + (M.Abbrs[i] != M.Procs[i] ? "  (" + M.Abbrs[i] + ")" : "")); it.Checked = !M.ProcAuto && M.S.ManualProc == i;
            it.Click += delegate { M.SetProcMode(false, ix); }; mm.DropDownItems.Add(it);
        }
        items.Add(mm);
    }
    [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr hWnd, IntPtr after, int x, int y, int cx, int cy, uint flags);
    [DllImport("user32.dll")] static extern IntPtr GetWindow(IntPtr hWnd, uint cmd);
    [DllImport("user32.dll")] static extern int GetWindowLong(IntPtr hWnd, int idx);
    static readonly IntPtr HWND_TOPMOST = new IntPtr(-1);
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint pid);
    [StructLayout(LayoutKind.Sequential)] struct RECT { public int Left, Top, Right, Bottom; }
    [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr hWnd, out RECT r);
    /// <summary>最前面を再主張する。VB_FERROTEC が新しい画面（TopMost の子/別ウィンドウ）を開くと、サイズ変更の無いアイコン表示中の PullerView が
    /// その下に隠れて操作できなくなることがあるため、監視周期ごとに呼ぶ（Z 順が既に最前面なら何も起きない）。</summary>
    public void EnsureTopMost()
    {
        if (!IsHandleCreated || IsDisposed || Closing || !Visible) return;
        try
        {
            // 自分より上に可視の TopMost 窓（自分の所有ダイアログ以外）があるときだけ SetWindowPos（毎秒の無駄な再配置を避ける）
            bool covered = false; IntPtr coverer = IntPtr.Zero; int me = System.Diagnostics.Process.GetCurrentProcess().Id;
            Rectangle my = new Rectangle(Left, Top, Width, Height);
            for (IntPtr h = GetWindow(Handle, 3 /*GW_HWNDPREV*/); h != IntPtr.Zero; h = GetWindow(h, 3))
            {
                if (!IsWindowVisible(h)) continue;
                if ((GetWindowLong(h, -20 /*GWL_EXSTYLE*/) & 0x8) == 0) continue;   // WS_EX_TOPMOST でない窓は Z 順上は常に下
                uint pid; GetWindowThreadProcessId(h, out pid); if ((int)pid == me) continue;   // 自プロセス（設定画面・確認ダイアログ・右クリックメニュー・影）は除外。自分のダイアログの下に潜り込まないため
                RECT r; if (!GetWindowRect(h, out r)) continue;
                Rectangle rr = Rectangle.Intersect(my, new Rectangle(r.Left, r.Top, r.Right - r.Left, r.Bottom - r.Top));
                if (rr.Width <= 0 || rr.Height <= 0) continue;   // 重なっていない窓（タスクバー Shell_TrayWnd 等）は無視。毎回の再設定の原因になっていた
                covered = true; coverer = h; break;
            }
            if (!covered) return;
            // 休止（頻度制限）は設けない: 操作者の素早い画面切替クリックで短時間に何度も隠れるのは正常な事象のため、毎回そのまま再主張する
            SetWindowPos(Handle, HWND_TOPMOST, 0, 0, 0, 0, 0x0001 | 0x0002 | 0x0010 /*NOSIZE|NOMOVE|NOACTIVATE*/); Log.Write("最前面を再設定（上にあった窓: " + HostWatch.WinInfo(coverer) + "）");
        }
        catch (Exception) { }
    }
    [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr hWnd);
    public void ApplyState()
    {
        int h = Surface.TotalHeight();
        int w = Surface.CurW;
        if (ClientSize.Height != h || ClientSize.Width != w) { ClientSize = new Size(w, h); if (!layered) using (GraphicsPath gp = Surface.Rounded(new RectangleF(0, 0, w, h), 8)) Region = new Region(gp); }
        if (!layered) Opacity = M.S.OpacityPct / 100.0;
        bool show = M.OverlayShown;
        if (show && !Visible) { Show(); FollowAnchor(); } else if (!show && Visible) Hide();
        if (Visible && !Surf.Dragging) { Point c = Clamp(Location); if (c != Location) { M.Log("PullerView 位置補正: 画面外 → (" + c.X + ", " + c.Y + ")"); Location = c; } }   // v45: アイコン⇄ウィンドウ切替後も画面内に収める
        Redraw(); EnsureTopMost();
    }
    protected override bool ShowWithoutActivation { get { return true; } }
}
}
