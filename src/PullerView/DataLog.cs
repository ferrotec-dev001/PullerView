// DataLog.cs — SPC 判定ログ CSV（V2-v17。生データ PV_yyyyMMdd.csv は廃止）
// 1 s ごとに、表示中のグラフ（最大 4 枠）の現在値 PV・SV・上下限の現在値（USL/UCL/LCL/LSL。SV 偏差モードは SV に追従した値）・範囲内外の判定と、
// 晶線解析の真偽度・NG を 1 行追記する。計測停止中の値は「最終値を継続する列（_Hold）」と「-1 を記録する列（_Stop）」の 2 種類を持つ。
// ファイル: <EXE>\log\SPC_yyyyMMdd.csv（PullerView.ini [Log] で変更可）。既定エンコード UTF-8（BOM 付き）。翌日 ZIP 化・保存日数超過で削除。
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Threading;
using System.Globalization;

namespace PullerView
{
    public static class DataLog
    {
        public const string Prefix = "SPC_";   // V2-v17: 生データ PV_yyyyMMdd.csv は廃止し、SPC 判定ログ SPC_yyyyMMdd.csv を記録する
        static readonly string[] Prefixes = { "SPC_", "PV_" };   // PV_ は旧版が残したファイルの圧縮・保存期間削除のためだけに扱う
        static StreamWriter w; static string curFile = ""; static DateTime lastFlush = DateTime.MinValue; static int errCount;

        static Encoding Enc()
        {
            string e = M.S.CsvEnc.ToLower().Replace("_", "-"); try { if (e == "utf-8" || e == "utf8" || e == "unicode") return new UTF8Encoding(true); if (e == "utf-16" || e == "utf16") return new UnicodeEncoding(false, true); return Encoding.GetEncoding(M.S.CsvEnc); }
            catch (Exception) { return new UTF8Encoding(true); }
        }
        public static string Folder { get { string Dir = M.S.CsvDir; return Path.IsPathRooted(Dir) ? Dir : Path.Combine(AppDomain.CurrentDomain.BaseDirectory, Dir); } }

        // 列: 共通 5 列 + グラフ 4 枠 × 10 列 + 晶線解析 9 列。グラフ枠の内容は工程で変わるため、項目名を行ごとに記録する。
        static readonly string[] GCols = { "Name", "PV", "SV", "USL", "UCL", "LCL", "LSL", "In", "Judge", "Confirmed" };
        static readonly string[] VCols = { "Vision_State", "Vision_Meas", "Vision_Stop", "Conf_Hold", "Conf_Stop", "NG_Hold", "NG_Stop", "Vision_Hit", "Vision_Cnt" };
        static string N(double v) { return double.IsNaN(v) || double.IsInfinity(v) ? "" : v.ToString("0.####", CultureInfo.InvariantCulture); }
        static string Code(St s) { switch (s) { case St.Normal: return "OK"; case St.CtrlHi: return "UCL_OVER"; case St.CtrlLo: return "LCL_UNDER"; case St.SpecHi: return "USL_OVER"; case St.SpecLo: return "LSL_UNDER"; case St.Skip: return "SKIP"; } return "NODATA"; }

        /// <summary>毎秒 1 行追記する（SPC の上下限・現在値・範囲内外判定と、晶線解析の真偽度・NG）。日付が変わればファイルを切り替える。UI スレッドから呼ぶ。</summary>
        public static void Write(DateTime time, string process)
        {
            if (!M.S.CsvLog) { if (w != null) Close(); return; }
            try
            {
                string f = Path.Combine(Folder, Prefix + time.ToString("yyyyMMdd") + ".csv");
                if (f != curFile || w == null) Open(f); else HousekeepIfDue();
                StringBuilder sb = new StringBuilder(512);
                sb.Append(time.ToString("yyyy/MM/dd")).Append(',').Append(time.ToString("HH:mm:ss")).Append(',');
                sb.Append(Q(process ?? "")).Append(',').Append(M.LengthAxis ? "mm" : "min").Append(',').Append(N(M.CurX));
                GraphCfg[] act = new GraphCfg[4]; foreach (GraphCfg c in M.Active()) if (c.N >= 1 && c.N <= 4) act[c.N - 1] = c;
                for (int n = 0; n < 4; n++)
                {
                    GraphCfg c = act[n]; if (c == null) { sb.Append(',', GCols.Length); continue; }
                    GraphState s = M.Slots[n]; double pv = s.Valid && s.LastPv != null ? s.LastPv.Value : double.NaN, sv = s.LastSv != null ? s.LastSv.Value : double.NaN;
                    bool lim = !c.DevMode || !double.IsNaN(sv);   // SV 偏差モードは SV が無いと上下限を決められない
                    int inr = s.Raw == St.Normal ? 1 : s.Raw == St.Skip || s.Raw == St.Invalid ? -1 : 0;   // 1=範囲内 0=範囲外 -1=判定対象外・データなし
                    sb.Append(',').Append(Q(c.Caption(M.S.Lang))).Append(',').Append(N(pv)).Append(',').Append(N(sv));
                    sb.Append(',').Append(lim ? N(c.EUsl(sv)) : "").Append(',').Append(lim ? N(c.EUcl(sv)) : "").Append(',').Append(lim ? N(c.ELcl(sv)) : "").Append(',').Append(lim ? N(c.ELsl(sv)) : "");
                    sb.Append(',').Append(inr).Append(',').Append(Code(s.Raw)).Append(',').Append(Code(s.Confirmed));
                }
                VisionLogRow v = VV.LogRow(DateTime.Now);
                sb.Append(',').Append(v.State).Append(',').Append(v.Meas ? 1 : 0).Append(',').Append(v.Stop);
                sb.Append(',').Append(N(v.ConfHold)).Append(',').Append(v.Meas ? N(v.Conf) : "-1");
                sb.Append(',').Append(v.NgHold < 0 ? "" : v.NgHold.ToString()).Append(',').Append(v.Meas && v.Ng >= 0 ? v.Ng.ToString() : "-1");
                sb.Append(',').Append(v.Hit).Append(',').Append(v.Cnt);
                w.WriteLine(sb.ToString()); w.Flush();   // 1 行/秒なので毎行フラッシュ（異常終了時に行が途中で切れて次回起動の行と連結するのを防ぐ）
            }
            catch (Exception ex) { if (errCount++ < 3) M.Log("CSV ログ書込失敗: " + ex.Message); }
        }
        static void Open(string f)
        {
            Close(); Housekeep();   // 日付が変わって新しい CSV を開くとき: 前日以前の CSV を ZIP 化し、保存期間を過ぎた ZIP を削除（背景スレッド）
            Directory.CreateDirectory(Path.GetDirectoryName(f));
            bool isNew = !File.Exists(f) || new FileInfo(f).Length == 0;
            if (!isNew) { try { using (FileStream fs = new FileStream(f, FileMode.Open, FileAccess.ReadWrite, FileShare.ReadWrite)) { fs.Seek(-1, SeekOrigin.End); if (fs.ReadByte() != '\n') { fs.Seek(0, SeekOrigin.End); fs.WriteByte((byte)'\r'); fs.WriteByte((byte)'\n'); M.Log("CSV ログ: 前回の最終行が途中で終わっていたため改行を補った"); } } } catch (Exception) { } }
            w = new StreamWriter(f, true, Enc()); curFile = f; lastFlush = DateTime.Now;
            if (isNew)
            {
                // ヘッダー 2 行: 列名（英数字。解析ツール用）／説明（表示言語）
                StringBuilder h1 = new StringBuilder("Date,Time,Process,XAxis,X");
                StringBuilder h2 = new StringBuilder(Lx.T("日付,時刻,工程,X軸の種類(mm=結晶長さ/min=経過分),X軸の値", "Date,Time,Process,X axis type (mm=crystal length/min=elapsed minutes),X value", "日期,时间,工序,X轴种类(mm=晶体长度/min=经过分钟),X轴值"));
                string[] gd = Lx.T("項目名|現在値 PV|設定値 SV|USL 現在値|UCL 現在値|LCL 現在値|LSL 現在値|範囲内=1 範囲外=0 対象外=-1|判定(毎秒)|判定(確定)", "Item|PV|SV|USL now|UCL now|LCL now|LSL now|in range=1 out=0 not judged=-1|Judge (each second)|Judge (confirmed)", "项目名|当前值 PV|设定值 SV|USL 当前值|UCL 当前值|LCL 当前值|LSL 当前值|范围内=1 范围外=0 不判定=-1|判定(每秒)|判定(确定)").Split('|');
                for (int n = 1; n <= 4; n++) for (int i = 0; i < GCols.Length; i++) { h1.Append(",G").Append(n).Append('_').Append(GCols[i]); h2.Append(',').Append(Lx.T("グラフ", "Graph ", "图表")).Append(n).Append(' ').Append(gd[i]); }
                string[] vd = Lx.T("晶線判定(OK/NG/WAIT/OFF)|晶線計測中=1 停止中=0|停止理由|真偽度% (停止中は最終値を継続)|真偽度% (停止中は-1)|NG=1 OK=0 (停止中は最終値を継続)|NG=1 OK=0 (停止中は-1)|検出数|測定数", "Seam judgement (OK/NG/WAIT/OFF)|measuring=1 stopped=0|stop reason|confidence % (last value held while stopped)|confidence % (-1 while stopped)|NG=1 OK=0 (last value held while stopped)|NG=1 OK=0 (-1 while stopped)|hits|count", "晶线判定(OK/NG/WAIT/OFF)|晶线测量中=1 停止中=0|停止原因|真伪度% (停止中保持最终值)|真伪度% (停止中为-1)|NG=1 OK=0 (停止中保持最终值)|NG=1 OK=0 (停止中为-1)|检出数|测定数").Split('|');
                for (int i = 0; i < VCols.Length; i++) { h1.Append(',').Append(VCols[i]); h2.Append(',').Append(vd[i]); }
                w.WriteLine(h1.ToString()); w.WriteLine(h2.ToString());
            }
            M.Log("CSV ログ: " + f + (isNew ? "（新規）" : "（追記）"));
        }
        static string Q(string s) { return s.IndexOf(',') >= 0 || s.IndexOf('"') >= 0 ? "\"" + s.Replace("\"", "\"\"") + "\"" : s; }
        // ===== 日次ローテーション: 当日以外の PV_yyyyMMdd.csv → PV_yyyyMMdd.zip（Deflate）→ CSV 削除。csv_keep_days（既定 90 日）より古い ZIP/CSV は削除 =====
        static readonly object hk = new object(); static bool hkRunning; static DateTime lastHk = DateTime.MinValue;
        /// <summary>日次整理を背景スレッドで開始（多重起動しない）。起動時・日付変更時・1 時間ごとに呼ばれる。</summary>
        public static void Housekeep()
        {
            if (!M.S.CsvLog) return;
            lock (hk) { if (hkRunning) return; hkRunning = true; lastHk = DateTime.Now; }
            Thread th = new Thread(delegate ()
            {
                try { HousekeepNow(); }
                catch (Exception ex) { M.Log("CSV ログ整理エラー: " + ex.Message); }
                finally { lock (hk) hkRunning = false; }
            });
            th.IsBackground = true; th.Priority = ThreadPriority.BelowNormal; th.Name = "CsvHousekeep"; th.Start();
        }
        /// <summary>Write() から 1 時間ごとに呼ぶ（日付をまたいでも書込みが無い場合の保険）。</summary>
        public static void HousekeepIfDue() { if ((DateTime.Now - lastHk).TotalMinutes >= 60) Housekeep(); }
        static void HousekeepNow()
        {
            string dir = Folder; if (!Directory.Exists(dir)) return;
            string today = DateTime.Now.ToString("yyyyMMdd"); int keep = Math.Max(1, M.S.CsvKeepDays); DateTime limit = DateTime.Today.AddDays(-keep);
            // 1) 前日以前の CSV を ZIP 化
            if (M.S.CsvZip)
              foreach (string px in Prefixes)
                foreach (string f in Directory.GetFiles(dir, px + "*.csv"))
                {
                    string stem = Path.GetFileNameWithoutExtension(f); string ymd = stem.Length >= px.Length + 8 ? stem.Substring(px.Length, 8) : "";
                    if (ymd.Length != 8 || ymd == today || string.Equals(f, curFile, StringComparison.OrdinalIgnoreCase)) continue;   // 当日・書込み中は対象外
                    string zip = Path.Combine(dir, stem + ".zip"), tmp = zip + ".tmp";
                    try
                    {
                        using (ZipWriter zw = new ZipWriter(tmp)) zw.AddFile(f, stem + ".csv");
                        if (File.Exists(zip)) File.Delete(zip); File.Move(tmp, zip);
                        long before = new FileInfo(f).Length, after = new FileInfo(zip).Length; File.Delete(f);
                        M.Log("CSV ログ圧縮: " + stem + ".csv " + (before / 1024) + "KB → " + stem + ".zip " + (after / 1024) + "KB");
                    }
                    catch (Exception ex) { M.Log("CSV ログ圧縮失敗: " + stem + " " + ex.Message); try { if (File.Exists(tmp)) File.Delete(tmp); } catch (Exception) { } }
                }
            try { EventLog.Cleanup(dir, limit, keep); } catch (Exception) { }
            // 2) 保存期間を過ぎた ZIP / CSV を削除（ファイル名の日付で判定）
            foreach (string px in Prefixes)
              foreach (string ext in new string[] { "zip", "csv", "jpg" })
                foreach (string f in Directory.GetFiles(dir, px + "*." + ext))
                {
                    string stem = Path.GetFileNameWithoutExtension(f); DateTime d;
                    if (stem.Length < px.Length + 8 || !DateTime.TryParseExact(stem.Substring(px.Length, 8), "yyyyMMdd", CultureInfo.InvariantCulture, DateTimeStyles.None, out d)) continue;
                    if (d < limit && !string.Equals(f, curFile, StringComparison.OrdinalIgnoreCase))
                    { try { File.Delete(f); M.Log("CSV ログ削除（" + keep + " 日超過）: " + Path.GetFileName(f)); } catch (Exception ex) { M.Log("CSV ログ削除失敗: " + Path.GetFileName(f) + " " + ex.Message); } }
                }
        }
        public static void Close() { try { if (w != null) { w.Flush(); w.Close(); } } catch (Exception) { } w = null; curFile = ""; }
    }
}
