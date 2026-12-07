// WriteForm.cs — データ書込みウィンドウ（V2-v21。RemotingService 経由の PLC 書込みテスト用）
// メインウィンドウのタイトル行（カメラのアイコンの左）の書込みアイコンから開く。10 行の表（アドレス／データ形式／書き込み値／書込み長さ／書込み対象）と「書込み」ボタン。
// 書込みは VB_FERROTEC.exe に実装済みの経路を使う: clsPcObj.stcSendPLC を設定 → clsPcObj.WriteMessage(eBTN_Execute, ePLC) → VB_FERROTEC.exe が sub_Plc_Set で PLC へ書く。
// ※ 実機の VB_FERROTEC.exe に接続中に「書込み」を押すと、本当に PLC へ書き込まれる。
// 表のアドレス・形式・長さは DataWrite.ini（EXE と同じフォルダ）に保存する。書き込み値と書込み対象（ON/OFF）は保存しない（開くたびに対象は OFF）。
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.Windows.Forms;

namespace PullerView
{
    /// <summary>表の 1 行。</summary>
    public class WriteRow
    {
        public string Addr = ""; public int Fmt; public string Val = ""; public int Bits = 16; public bool On;   // Fmt: 0=Int 1=Hex 2=Bin
        public int AddrNo { get { int a; return int.TryParse(Addr, out a) && a >= 0 ? a : -1; } }
        /// <summary>書き込み値を数値（下位 Bits ビット）にする。空・書式不正・範囲外は false。</summary>
        public bool TryValue(out uint v) { return WriteData.Parse(Val, Fmt, Bits, out v); }
    }

    public static class WriteData
    {
        public const int RowCount = 10; public static string FileName = "DataWrite.ini";
        public static string Device = "R";   // TP_SendPLCData.strDevice（VB_FERROTEC.exe の sub_Plc_Set は R デバイスへ書く）
        public static WriteRow[] Rows = NewRows();
        static WriteRow[] NewRows() { WriteRow[] r = new WriteRow[RowCount]; for (int i = 0; i < RowCount; i++) r[i] = new WriteRow(); return r; }

        public static bool Parse(string s, int fmt, int bits, out uint v)
        {
            v = 0; s = (s ?? "").Trim(); if (s == "") return false;
            try
            {
                if (fmt == 0)
                {
                    long l; if (!long.TryParse(s, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out l)) return false;
                    long min = bits == 16 ? short.MinValue : int.MinValue, max = bits == 16 ? ushort.MaxValue : uint.MaxValue; if (l < min || l > max) return false;
                    v = bits == 16 ? (uint)(l & 0xFFFF) : (uint)(l & 0xFFFFFFFFL); return true;
                }
                int maxLen = fmt == 1 ? bits / 4 : bits; if (s.Length > maxLen) return false;
                foreach (char c in s) if (fmt == 1 ? !Uri.IsHexDigit(c) : (c != '0' && c != '1')) return false;
                v = Convert.ToUInt32(s, fmt == 1 ? 16 : 2); return true;
            }
            catch (Exception) { return false; }
        }
        /// <summary>数値を表示形式の文字列にする。Int は符号付き。</summary>
        public static string Format(uint v, int fmt, int bits)
        {
            if (bits == 16) v &= 0xFFFF;
            if (fmt == 1) return v.ToString(bits == 16 ? "X4" : "X8");
            if (fmt == 2) return Convert.ToString((long)v, 2).PadLeft(bits, '0');
            return bits == 16 ? ((short)(ushort)v).ToString() : ((int)v).ToString();
        }
        /// <summary>受信済みデータからアドレスの現在値を読む（ZR110000〜112299＝intIOBit、R104000〜＝intManual）。読めないアドレスは false。32 bit は addr が下位ワード。</summary>
        public static bool Current(HostSample sm, int addr, int bits, out uint v)
        {
            v = 0; if (sm == null || addr < 0) return false; int[] arr; int i;
            if (ZrMap.InRange(addr)) { arr = sm.IoBit; i = addr - ZrMap.Base; } else if (addr >= ManualBase) { arr = sm.Manual; i = addr - ManualBase; } else return false;
            int n = bits == 16 ? 1 : 2; if (arr == null || i < 0 || i + n > arr.Length) return false;
            v = (uint)(arr[i] & 0xFFFF); if (n == 2) v |= (uint)(arr[i + 1] & 0xFFFF) << 16; return true;
        }
        public const int ManualBase = 104000;   // stcRealData.intManual[0] のアドレス（R104000〜）
        /// <summary>現在値を読めた行の書き込み値を現在値にする。戻り値＝読めた行数。</summary>
        public static int FillCurrent(HostSample sm) { int n = 0; foreach (WriteRow r in Rows) { uint v; if (r.AddrNo >= 0 && Current(sm, r.AddrNo, r.Bits, out v)) { r.Val = Format(v, r.Fmt, r.Bits); n++; } } return n; }

        public static void Load()
        {
            Rows = NewRows(); Ini ini = Ini.Load(Ini.InExeDir(FileName)); Device = ini.Get("Write", "device", "R").Trim(); if (Device == "") Device = "R";
            for (int i = 0; i < RowCount; i++)
            {
                string[] p = ini.Get("Write", "row" + (i + 1), "").Split(','); WriteRow r = Rows[i]; int a;
                if (p.Length >= 1 && int.TryParse(p[0].Trim(), out a) && a >= 0) r.Addr = a.ToString();
                if (p.Length >= 2) { string f = p[1].Trim().ToLowerInvariant(); r.Fmt = f == "hex" ? 1 : f == "bin" ? 2 : 0; }
                if (p.Length >= 3) r.Bits = p[2].Trim() == "32" ? 32 : 16;
            }
        }
        public static void Save()
        {
            Ini ini = new Ini(); ini.Set("Write", "device", Device);
            for (int i = 0; i < RowCount; i++) { WriteRow r = Rows[i]; ini.Set("Write", "row" + (i + 1), r.Addr + "," + (r.Fmt == 1 ? "hex" : r.Fmt == 2 ? "bin" : "int") + "," + r.Bits); }
            ini.Save(Ini.InExeDir(FileName), new[] { "; DataWrite.ini — データ書込みウィンドウの表（RemotingService 経由の PLC 書込みテスト用）", "; rowN=アドレス,データ形式(int/hex/bin),書込み長さ(16/32)   書き込み値と書込み対象（ON/OFF）は保存しない", "; device=VB_FERROTEC.exe へ渡すデバイス名（TP_SendPLCData.strDevice。既定 R）" });
        }
        /// <summary>書込み対象が ON の行を検査して書込み項目にする。err≠null なら書込みしない。</summary>
        public static List<PlcWrite> Build(out string err)
        {
            err = null; List<PlcWrite> list = new List<PlcWrite>();
            for (int i = 0; i < RowCount; i++)
            {
                WriteRow r = Rows[i]; if (!r.On) continue; uint v; string no = Lx.T("行 ", "Row ", "第 ") + (i + 1) + Lx.T(": ", ": ", " 行: ");
                if (r.AddrNo < 0) { err = no + Lx.T("アドレスが入力されていません", "address is empty", "未输入地址"); return null; }
                if (!r.TryValue(out v)) { err = no + (r.Val.Trim() == "" ? Lx.T("書き込み値が入力されていません", "write value is empty", "未输入写入值") : Lx.T("書き込み値が範囲外か、形式に合いません", "write value is out of range or malformed", "写入值超出范围或格式不符")); return null; }
                PlcWrite w = new PlcWrite(); w.Device = Device; w.Address = r.AddrNo;
                w.Data = r.Bits == 16 ? new[] { (int)(short)(ushort)(v & 0xFFFF) } : new[] { (int)(short)(ushort)(v & 0xFFFF), (int)(short)(ushort)(v >> 16) };   // 1 ワード＝符号付き 16 bit。32 bit は下位ワード→上位ワード
                list.Add(w);
            }
            if (list.Count == 0) err = Lx.T("書込み対象が ON の行がありません", "No row has Write target ON", "没有写入对象为 ON 的行");
            return err == null ? list : null;
        }
    }

    /// <summary>表・テンキーを描くパネル。</summary>
    public class WritePanel : DarkPanel
    {
        int selRow = -1, selCol;   // selCol: 0=アドレス 1=書き込み値
        string tbuf = ""; public string Msg = ""; public Color MsgColor = GR; public Action WriteClicked, ReloadClicked;
        public const int ColNo = 34, ColAddr = 96, ColFmt = 146, ColVal = 180, ColLen = 122;   // 残りが「書込み対象」
        static string[] FmtNames = { "Int", "Hex", "Bin" };
        public void Say(string s, Color c) { Msg = s; MsgColor = c; Invalidate(); }
        WriteRow Sel { get { return selRow < 0 ? null : WriteData.Rows[selRow]; } }
        bool HexOk { get { return selRow >= 0 && selCol == 1 && Sel.Fmt == 1; } }
        int MaxLen { get { if (selRow < 0) return 0; if (selCol == 0) return 7; WriteRow r = Sel; return r.Fmt == 0 ? 11 : r.Fmt == 1 ? r.Bits / 4 : r.Bits; } }
        string CellLabel { get { return Lx.T("行 ", "Row ", "第 ") + (selRow + 1) + Lx.T("", "", " 行") + "  " + (selCol == 0 ? Lx.T("アドレス", "Address", "地址") : Lx.T("書き込み値", "Write value", "写入值") + " (" + FmtNames[Sel.Fmt] + " / " + Sel.Bits + "Bit)"); } }
        string RangeText
        {
            get
            {
                if (selCol == 0) return Lx.T("範囲 0 ～ 9999999（10 進数）", "Range 0 - 9999999 (decimal)", "范围 0 ～ 9999999（十进制）"); WriteRow r = Sel;
                if (r.Fmt == 1) return Lx.T("16 進 ", "Hex, ", "十六进制 ") + r.Bits / 4 + Lx.T(" 桁まで", " digits max", " 位以内");
                if (r.Fmt == 2) return Lx.T("2 進 ", "Binary, ", "二进制 ") + r.Bits + Lx.T(" 桁まで", " digits max", " 位以内");
                return Lx.T("範囲 ", "Range ", "范围 ") + (r.Bits == 16 ? "-32768 ～ 65535" : "-2147483648 ～ 4294967295");
            }
        }
        void Select(int row, int col) { if (selRow == row && selCol == col) return; if (!Commit()) return; selRow = row; selCol = col; tbuf = ""; Focus(); Invalidate(); }
        /// <summary>入力中の文字列を確定する。不正なら false（選択はそのまま）。</summary>
        bool Commit()
        {
            if (selRow < 0 || tbuf == "") return true; WriteRow r = Sel;
            if (selCol == 0)
            {
                int a; if (!int.TryParse(tbuf, out a) || a < 0) { Err(Lx.T("アドレスは 0 以上の整数で入力してください", "Address must be an integer of 0 or more", "地址请输入 0 以上的整数")); return false; }
                r.Addr = a.ToString(); tbuf = ""; uint cv; if (WriteData.Current(M.LastSample, a, r.Bits, out cv)) r.Val = WriteData.Format(cv, r.Fmt, r.Bits);   // 読めるアドレスなら現在値を入れる
            }
            else
            {
                uint v; if (!WriteData.Parse(tbuf, r.Fmt, r.Bits, out v)) { Err(Lx.T("範囲外か、形式に合いません: ", "Out of range or malformed: ", "超出范围或格式不符: ") + RangeText); return false; }
                r.Val = r.Fmt == 0 ? long.Parse(tbuf, CultureInfo.InvariantCulture).ToString() : WriteData.Format(v, r.Fmt, r.Bits); tbuf = "";
            }
            Touch(); return true;
        }
        void SetFmt(int row, int f)
        {
            if (!Commit()) return; WriteRow r = WriteData.Rows[row]; uint v; bool ok = r.TryValue(out v); r.Fmt = f; if (ok) r.Val = WriteData.Format(v, f, r.Bits); else r.Val = "";
            if (selRow == row) tbuf = ""; Touch();
        }
        void SetBits(int row, int b)
        {
            if (!Commit()) return; WriteRow r = WriteData.Rows[row]; if (r.Bits == b) return; uint v; bool ok = r.TryValue(out v);
            if (ok && b == 32 && r.Fmt == 0 && (v & 0x8000) != 0 && r.Val.Trim().StartsWith("-")) v |= 0xFFFF0000;   // 負の数は符号を保つ
            r.Bits = b; uint cv;
            if (ok && (b == 32 || v <= 0xFFFF || (v >> 15) == 0x1FFFF)) r.Val = WriteData.Format(v, r.Fmt, b); else if (r.AddrNo >= 0 && WriteData.Current(M.LastSample, r.AddrNo, b, out cv)) r.Val = WriteData.Format(cv, r.Fmt, b); else r.Val = "";
            if (selRow == row) tbuf = ""; Touch();
        }
        public bool CommitPending() { bool ok = Commit(); if (ok) { selRow = -1; Invalidate(); } return ok; }
        void K(string k)
        {
            if (k == "TAB") { MoveNext(1); return; }
            if (selRow < 0) return;
            switch (k)
            {
                case "BS": if (tbuf.Length > 0) tbuf = tbuf.Substring(0, tbuf.Length - 1); break;
                case "CLR": if (tbuf != "") tbuf = ""; else { if (selCol == 0) { Sel.Addr = ""; Sel.Val = ""; Sel.On = false; } else Sel.Val = ""; Touch(); } break;
                case "ENTER": if (Commit()) selRow = -1; break;
                case "ESC": tbuf = ""; selRow = -1; break;
                case "±": if (selCol == 1 && Sel.Fmt == 0) tbuf = tbuf.StartsWith("-") ? tbuf.Substring(1) : "-" + tbuf; break;
                default:
                    if (k.Length != 1 || tbuf.Length >= MaxLen) break; char c = char.ToUpperInvariant(k[0]);
                    bool ok = selCol == 0 || Sel.Fmt == 0 ? char.IsDigit(c) : Sel.Fmt == 1 ? Uri.IsHexDigit(c) : (c == '0' || c == '1');
                    if (ok) tbuf += c; break;
            }
            Invalidate();
        }
        void MoveNext(int dir)
        {
            if (!Commit()) return; int i = selRow < 0 ? (dir > 0 ? -1 : 0) : selRow * 2 + selCol; i = (i + dir + WriteData.RowCount * 2) % (WriteData.RowCount * 2);
            selRow = i / 2; selCol = i % 2; tbuf = ""; Invalidate();
        }
        protected override void OnKeyDown(KeyEventArgs e)
        {
            switch (e.KeyCode)
            {
                case Keys.Enter: K("ENTER"); e.Handled = true; break;
                case Keys.Escape: K("ESC"); e.Handled = true; break;
                case Keys.Tab: MoveNext(e.Shift ? -1 : 1); e.Handled = true; break;
                case Keys.Back: K("BS"); e.Handled = true; break;
                case Keys.Delete: K("CLR"); e.Handled = true; break;
                case Keys.Up: if (selRow > 0 && Commit()) { selRow--; tbuf = ""; Invalidate(); } e.Handled = true; break;
                case Keys.Down: if (selRow >= 0 && selRow < WriteData.RowCount - 1 && Commit()) { selRow++; tbuf = ""; Invalidate(); } e.Handled = true; break;
            }
        }
        protected override void OnKeyPress(KeyPressEventArgs e)
        {
            char ch = e.KeyChar;
            if (ch == '-' || ch == '+') K("±"); else if (Uri.IsHexDigit(ch)) K(ch.ToString());
            e.Handled = true;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics; BeginPaint(g);
            int kx = Width - 276 - 12, lx = 12, lw = kx - 12 - lx; Rectangle card = new Rectangle(lx, 12, lw, Height - 24); Box(g, card, CARD, null, 10, 1);
            Txt(g, Lx.T("データ書込み（RemotingService → VB_FERROTEC.exe → PLC）", "Data write (RemotingService → VB_FERROTEC.exe → PLC)", "数据写入（RemotingService → VB_FERROTEC.exe → PLC）"), 10.5f, WH, lx + 16, 22, true);
            // ---- 表 ----
            int tx = lx + 12, tw = lw - 24, ty = 54, hh = 28, rh = 42; int[] cw = { ColNo, ColAddr, ColFmt, ColVal, ColLen, tw - ColNo - ColAddr - ColFmt - ColVal - ColLen }; int[] cx = new int[6]; cx[0] = tx; for (int i = 1; i < 6; i++) cx[i] = cx[i - 1] + cw[i - 1];
            Box(g, new Rectangle(tx, ty, tw, hh), DK, null, 6, 1);
            string[] head = { "No.", Lx.T("アドレス", "Address", "地址"), Lx.T("データ形式", "Data format", "数据格式"), Lx.T("書き込み値", "Write value", "写入值"), Lx.T("書込み長さ", "Length", "写入长度"), Lx.T("書込み対象", "Write target", "写入对象") };
            for (int i = 0; i < 6; i++) TxtC(g, head[i], 8.5f, GR, new RectangleF(cx[i], ty, cw[i], hh), false);
            for (int r = 0; r < WriteData.RowCount; r++)
            {
                WriteRow row = WriteData.Rows[r]; int y = ty + hh + 4 + r * rh, rr = r; int fy = y + 5, fh = rh - 10;
                if (row.On) Box(g, new Rectangle(tx, y + 1, tw, rh - 2), Color.FromArgb(0x2E, 0x45, 0x38), null, 6, 1);
                TxtC(g, (r + 1).ToString(), 9f, GR, new RectangleF(cx[0], y, cw[0], rh), false);
                for (int col = 0; col < 2; col++)
                {
                    int ci = col == 0 ? 1 : 3, cc = col; Rectangle fr = new Rectangle(cx[ci] + 4, fy, cw[ci] - 8, fh); bool act = selRow == r && selCol == col;
                    Box(g, fr, FIELD, act ? CY : LINE, 7, act ? 2 : 1);
                    string s = act ? tbuf + "_" : (col == 0 ? row.Addr : row.Val); float pt = 11f; while (pt > 5.5f && TW(g, s, pt) > fr.Width - 12) pt -= 0.5f;
                    using (Font f = F(pt, false)) using (SolidBrush b = new SolidBrush(act ? CY : WH)) { StringFormat sf = new StringFormat(); sf.Alignment = StringAlignment.Far; sf.LineAlignment = StringAlignment.Center; sf.FormatFlags = StringFormatFlags.NoWrap; g.DrawString(s, f, b, new RectangleF(fr.X + 4, fr.Y, fr.Width - 10, fr.Height), sf); }
                    Add(fr, delegate { Select(rr, cc); }, null);
                }
                Segment(g, cx[2] + 6, fy + 1, fh - 2, FmtNames, row.Fmt, delegate (int f) { SetFmt(rr, f); }, 9f, 20);
                Segment(g, cx[4] + 6, fy + 1, fh - 2, new[] { "16Bit", "32Bit" }, row.Bits == 16 ? 0 : 1, delegate (int b) { SetBits(rr, b == 0 ? 16 : 32); }, 9f, 18);
                Rectangle tr = new Rectangle(cx[5] + (cw[5] - 58) / 2, y + (rh - 28) / 2, 58, 28); Toggle(g, tr, row.On);
                Add(new Rectangle(cx[5], y, cw[5], rh), delegate { if (!Commit()) return; row.On = !row.On; Touch(); }, null);
            }
            // ---- 表の下: 書込みボタン ----
            int by = ty + hh + 4 + WriteData.RowCount * rh + 10; int on = 0; foreach (WriteRow r in WriteData.Rows) if (r.On) on++;
            string wt = Lx.T("書込み", "Write", "写入") + (on > 0 ? Lx.T("（対象 " + on + " 件）", " (" + on + " selected)", "（对象 " + on + " 项）") : "");
            int ww = Math.Max(200, (int)TW(g, wt, 12f) + 56); Rectangle wr = new Rectangle(tx, by, ww, 46);
            Box(g, wr, on == 0 ? BTN : Hover(wr) ? Color.FromArgb(0xFF, 0x7A, 0x7A) : RED, null, 9, 1); TxtC(g, wt, 12f, on == 0 ? GR : WH, wr, true); Add(wr, delegate { if (WriteClicked != null) WriteClicked(); }, null);
            string rt = Lx.T("現在値を読込", "Load current values", "读取当前值"); int rw2 = (int)TW(g, rt, 10f) + 40; Rectangle rr2 = new Rectangle(wr.Right + 10, by, rw2, 46);
            Box(g, rr2, Hover(rr2) ? Color.FromArgb(0x5A, 0x5A, 0x66) : BTN, null, 9, 1); TxtC(g, rt, 10f, WH, rr2, false); Add(rr2, delegate { if (ReloadClicked != null) ReloadClicked(); }, null);
            string st = M.Sim ? Lx.T("模擬データで動作中（VB_FERROTEC.exe とは通信しません）", "Simulated data (no VB_FERROTEC.exe link)", "模拟数据运行中（不与 VB_FERROTEC.exe 通信）") : HostLink.Active != null && HostLink.Active.Connected ? Lx.T("VB_FERROTEC.exe 接続中", "VB_FERROTEC.exe connected", "VB_FERROTEC.exe 已连接") : Lx.T("VB_FERROTEC.exe 未接続", "VB_FERROTEC.exe not connected", "VB_FERROTEC.exe 未连接");
            bool conn = !M.Sim && HostLink.Active != null && HostLink.Active.Connected;
            using (SolidBrush b = new SolidBrush(conn ? GRN : GR)) g.FillEllipse(b, rr2.Right + 16, by + 9, 10, 10); Txt(g, st, 8.5f, conn ? WH : GR, rr2.Right + 32, by + 5, false);
            Txt(g, Lx.T("デバイス: ", "Device: ", "软元件: ") + WriteData.Device, 8.5f, GR, rr2.Right + 32, by + 24, false);
            bool showErr = err != "" && (DateTime.Now - errAt).TotalSeconds < 4; string m = showErr ? err : Msg;
            if (m != "") { using (Font f = F(9f, false)) using (SolidBrush b = new SolidBrush(showErr ? RED : MsgColor)) g.DrawString(m, f, b, new RectangleF(tx, by + 54, tw, 34)); }
            // ---- 右: テンキー（0-9・A-F）----
            DrawPad(g, kx);
        }
        void DrawPad(Graphics g, int rx)
        {
            int rw = 276; Rectangle K0 = new Rectangle(rx, 12, rw, Height - 24); Box(g, K0, CARD, null, 10, 1);
            string head = Lx.T("テンキー  — 入力中: ", "Keypad  — Editing: ", "数字键盘  — 输入中: "); Txt(g, head, 8.5f, GR, rx + 16, 20, false);
            Txt(g, selRow < 0 ? Lx.T("（欄を選択）", "(select a cell)", "（请选择栏）") : CellLabel, 8.5f, CY, rx + 16, 36, false);
            Rectangle disp = new Rectangle(rx + 16, 58, rw - 32, 52); Box(g, disp, Color.FromArgb(0x14, 0x14, 0x18), selRow >= 0 ? CY : LINE, 8, 2);
            string ds = selRow < 0 ? "" : tbuf != "" ? tbuf : selCol == 0 ? Sel.Addr : Sel.Val; float dp = 18f; while (dp > 7f && TW(g, ds, dp) > disp.Width - 20) dp -= 0.5f;
            using (Font f = F(dp, false)) using (SolidBrush b = new SolidBrush(selRow < 0 ? GR : WH)) { StringFormat sf = new StringFormat(); sf.Alignment = StringAlignment.Far; sf.FormatFlags = StringFormatFlags.NoWrap; g.DrawString(ds, f, b, new RectangleF(disp.X + 6, disp.Y + 5, disp.Width - 14, 30), sf); }
            if (selRow >= 0) Txt(g, RangeText, 7.5f, GR, disp.X + 8, disp.Bottom - 16, false);
            string[][] keys = { new[] { "D", "E", "F" }, new[] { "A", "B", "C" }, new[] { "7", "8", "9" }, new[] { "4", "5", "6" }, new[] { "1", "2", "3" }, new[] { "±", "0", "BS" } };
            int kw = 72, kh = 44, ky = 122;
            for (int r = 0; r < 6; r++) for (int col = 0; col < 3; col++)
            {
                string k = keys[r][col]; Rectangle kr = new Rectangle(rx + 16 + col * (kw + 8), ky + r * (kh + 8), kw, kh); bool hex = r < 2, en = hex ? HexOk : k == "±" ? (selRow >= 0 && selCol == 1 && Sel.Fmt == 0) : true;
                Color bg = k == "BS" ? BTNR : hex ? Color.FromArgb(0x3E, 0x4A, 0x5C) : BTN; if (!en) bg = Color.FromArgb(0x33, 0x33, 0x3A); else if (Hover(kr)) bg = ControlPaint.Light(bg, 0.25f);
                Box(g, kr, bg, null, 9, 1); TxtC(g, k, k == "BS" ? 10f : 14f, en ? WH : Color.FromArgb(0x6A, 0x6A, 0x72), kr, false);
                if (en) Add(kr, delegate { K(k); }, null);
            }
            int yy = ky + 6 * (kh + 8); int hw = (rw - 32 - 8) / 2;
            Rectangle cr = new Rectangle(rx + 16, yy, hw, kh), nr = new Rectangle(rx + 16 + hw + 8, yy, hw, kh);
            Box(g, cr, Hover(cr) ? Color.FromArgb(0x6A, 0x4A, 0x4A) : BTNR, null, 9, 1); TxtC(g, Lx.T("クリア", "Clear", "清除"), 10f, WH, cr, false); Add(cr, delegate { K("CLR"); }, null);
            Box(g, nr, Hover(nr) ? Color.FromArgb(0x5A, 0x5A, 0x66) : BTN, null, 9, 1); TxtC(g, Lx.T("次へ", "Next", "下一项"), 10f, WH, nr, false); Add(nr, delegate { K("TAB"); }, null);
            yy += kh + 10; Rectangle okr = new Rectangle(rx + 16, yy, rw - 32, 50); Box(g, okr, Hover(okr) ? Color.FromArgb(0x7F, 0xD8, 0xFF) : CY, null, 9, 1); TxtC(g, Lx.T("確定 (Enter)", "Enter", "确定 (Enter)"), 12f, DK, okr, true); Add(okr, delegate { K("ENTER"); }, null);
            yy += 58;
            Txt(g, Lx.T("・物理キーボードでも入力可（0-9 A-F - / Enter 確定 /", "- Physical keyboard also accepted (0-9 A-F - / Enter /", "・也可使用实体键盘（0-9 A-F - / Enter 确定 /"), 7.5f, GR, rx + 16, yy, false);
            Txt(g, Lx.T("  Esc 取消 / Tab 次の欄 / Delete クリア）", "  Esc cancel / Tab next cell / Delete clear)", "  Esc 取消 / Tab 下一栏 / Delete 清除）"), 7.5f, GR, rx + 16, yy + 15, false);
        }
    }

    /// <summary>データ書込みウィンドウ（設定ウィンドウと同じ外観）。</summary>
    public class WriteForm : Form
    {
        WritePanel panel; const int HeadH = 48, FootH = 58, W = 1000, H = 720; Point mouse = new Point(-1, -1); Rectangle closeR; bool busy;
        public WriteForm()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
            Text = "PullerView " + Title; FormBorderStyle = FormBorderStyle.None; ShowInTaskbar = false; TopMost = true; StartPosition = FormStartPosition.Manual;
            ClientSize = new Size(W, H); BackColor = DarkPanel.BG; Font = new Font(DarkPanel.UiFont, 9f);
            WriteData.Load(); int n = WriteData.FillCurrent(M.LastSample);   // 開いたとき: 書込み対象アドレスに数値があれば（現在値を読めれば）表示する
            panel = new WritePanel(); panel.Bounds = new Rectangle(0, HeadH, W, H - HeadH - FootH); Controls.Add(panel);
            panel.WriteClicked = DoWrite; panel.ReloadClicked = delegate { if (!panel.CommitPending()) return; int k = WriteData.FillCurrent(M.LastSample); panel.Say(k > 0 ? Lx.T("現在値を読み込みました: " + k + " 行", "Loaded current values: " + k + " rows", "已读取当前值: " + k + " 行") : Lx.T("現在値を読めるアドレスがありません（読めるのは受信中の ZR110000〜112299 と R104000〜）", "No readable address (readable: received ZR110000-112299 and R104000-)", "没有可读取当前值的地址（可读: 接收中的 ZR110000～112299 和 R104000～）"), k > 0 ? DarkPanel.GRN : DarkPanel.AMB); };
            if (n > 0) panel.Msg = Lx.T("現在値を表示しました: " + n + " 行", "Current values shown: " + n + " rows", "已显示当前值: " + n + " 行");
            using (GraphicsPath p = DarkPanel.RR(new Rectangle(0, 0, W, H), 10)) Region = new Region(p);
            Shown += delegate { panel.Focus(); };
            FormClosing += delegate { try { WriteData.Save(); } catch (Exception ex) { M.Log("DataWrite.ini 保存失敗: " + ex.Message); } };
        }
        static string Title { get { return Lx.T("データ書込み", "Data write", "数据写入"); } }

        void DoWrite()
        {
            if (busy || !panel.CommitPending()) return;
            string err; List<PlcWrite> list = WriteData.Build(out err);
            if (err != null) { panel.Say(err, DarkPanel.RED); return; }
            if (M.Sim || HostLink.Active == null) { panel.Say(Lx.T("書込みできません: 模擬データで動作中です（VB_FERROTEC.exe と通信していません）", "Cannot write: running on simulated data (no VB_FERROTEC.exe link)", "无法写入: 正在以模拟数据运行（未与 VB_FERROTEC.exe 通信）"), DarkPanel.RED); return; }
            if (!HostLink.Active.Connected) { panel.Say(Lx.T("書込みできません: VB_FERROTEC.exe が接続していません", "Cannot write: VB_FERROTEC.exe is not connected", "无法写入: VB_FERROTEC.exe 未连接"), DarkPanel.RED); return; }
            System.Text.StringBuilder sb = new System.Text.StringBuilder(Lx.T("次の値を PLC へ書き込みます。よろしいですか？", "Write the following values to the PLC?", "将以下数值写入 PLC。确定吗？")); sb.Append("\n");
            foreach (PlcWrite w in list) sb.Append("\n").Append(w.Text);
            if (MessageBox.Show(this, sb.ToString(), "PullerView " + Title, MessageBoxButtons.OKCancel, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) != DialogResult.OK) { panel.Say(Lx.T("書込みを取り消しました", "Write cancelled", "已取消写入"), DarkPanel.GR); return; }
            busy = true; panel.Say(Lx.T("書込み要求を送信中…", "Sending write request...", "正在发送写入请求…"), DarkPanel.AMB);
            HostLink link = HostLink.Active;
            System.Threading.ThreadPool.QueueUserWorkItem(delegate
            {
                string res = link.WritePlc(list);
                try { BeginInvoke(new Action(delegate { busy = false; panel.Say(res == null ? DateTime.Now.ToString("HH:mm:ss ") + Lx.T("書込み要求を VB_FERROTEC.exe へ送信しました: " + list.Count + " 件（PLC への書込み結果は VB_FERROTEC.exe 側で確認してください）", "Write request sent to VB_FERROTEC.exe: " + list.Count + " item(s) (check the PLC result on the VB_FERROTEC.exe side)", "已向 VB_FERROTEC.exe 发送写入请求: " + list.Count + " 项（PLC 写入结果请在 VB_FERROTEC.exe 侧确认）") : Lx.T("書込み失敗: ", "Write failed: ", "写入失败: ") + res, res == null ? DarkPanel.GRN : DarkPanel.RED); })); } catch (Exception) { }
            });
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics; g.SmoothingMode = SmoothingMode.AntiAlias; g.TextRenderingHint = M.TextHint(false);
            using (SolidBrush b = new SolidBrush(DarkPanel.DK)) { g.FillRectangle(b, 0, 0, Width, HeadH); g.FillRectangle(b, 0, Height - FootH, Width, FootH); }
            using (Font f = new Font(DarkPanel.UiFont, 13f, FontStyle.Bold)) using (SolidBrush b = new SolidBrush(DarkPanel.WH)) g.DrawString("PullerView " + Title, f, b, 16, 12);
            using (Font f = new Font(DarkPanel.UiFont, 14f)) using (SolidBrush b = new SolidBrush(DarkPanel.GR)) g.DrawString("×", f, b, Width - 34, 10);
            using (Font f = new Font(DarkPanel.UiFont, 8.5f)) using (SolidBrush b = new SolidBrush(DarkPanel.AMB))
            {
                g.DrawString(Lx.T("注意: VB_FERROTEC.exe に接続中に「書込み」を押すと、実際に PLC へ書き込みます。", "Caution: pressing Write while VB_FERROTEC.exe is connected really writes to the PLC.", "注意: 在 VB_FERROTEC.exe 连接中按“写入”会实际写入 PLC。"), f, b, 16, Height - FootH + 10);
                using (SolidBrush b2 = new SolidBrush(DarkPanel.GR)) g.DrawString(Ini.InExeDir(WriteData.FileName) + Lx.T("（アドレス・形式・長さを保存）", " (address / format / length are saved)", "（保存地址、格式、长度）"), f, b2, 16, Height - FootH + 30);
            }
            string ct = Lx.T("閉じる", "Close", "关闭");
            using (Font f = new Font(DarkPanel.UiFont, 10f))
            {
                int w = Math.Max(84, (int)g.MeasureString(ct, f).Width + 36); closeR = new Rectangle(Width - 16 - w, Height - FootH + 10, w, 38); Color c = DarkPanel.BTN; if (closeR.Contains(mouse)) c = ControlPaint.Light(c, 0.2f);
                using (GraphicsPath p = DarkPanel.RR(closeR, 8)) using (SolidBrush b = new SolidBrush(c)) g.FillPath(b, p);
                StringFormat sf = new StringFormat(); sf.Alignment = StringAlignment.Center; sf.LineAlignment = StringAlignment.Center; using (SolidBrush b = new SolidBrush(DarkPanel.WH)) g.DrawString(ct, f, b, closeR, sf);
            }
            using (Pen p = new Pen(Color.FromArgb(0x60, 0x60, 0x6A))) using (GraphicsPath gp = DarkPanel.RR(new Rectangle(0, 0, Width - 1, Height - 1), 10)) g.DrawPath(p, gp);
        }
        bool drag; Point dragStart, formStart;
        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e); mouse = e.Location;
            if (drag) { Point d = Control.MousePosition; Location = new Point(formStart.X + d.X - dragStart.X, formStart.Y + d.Y - dragStart.Y); return; }
            if (e.Y > Height - FootH) Invalidate();
        }
        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if ((e.Y < HeadH && e.X > Width - 44) || closeR.Contains(e.Location)) { if (panel.CommitPending()) Close(); return; }
            if (e.Y < HeadH) { drag = true; dragStart = Control.MousePosition; formStart = Location; }
        }
        protected override void OnMouseUp(MouseEventArgs e) { base.OnMouseUp(e); drag = false; }
        protected override void OnMouseCaptureChanged(EventArgs e) { base.OnMouseCaptureChanged(e); drag = false; }
    }
}
