// VisionView（晶線解析）の本体: VisionView.ini の読み書き、画像の入力（カメラ: CV シリーズ TCP または XG-X／ファイル再生／模擬カメラ）、
// 「シールドで隠れている場合は判定しない」ルール、真偽度と OK／NG の判定、イベント。解析そのものは VisionAnalyzer.cs。
// VB_FERROTEC.exe・カメラのどちらとも接続せずに、ファイル再生だけで受信以外の全機能が動く。
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.Globalization;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows.Forms;
using Ferrotec.CvImageSaver40;

namespace PullerView
{
    /// <summary>VisionView.ini（EXE と同じフォルダ）の読み書き。値は VisionCfg／CameraCfg と、このクラスの補助項目に入る。</summary>
    public static class VisionIni
    {
        public static bool Pane = true; public static double Gain = 3.4, Gamma = 0.55, PairTol = 10, Aspect = 0.93; public static string Loaded = "";
        // V2-v25 CPU 負荷の制限: 解析に使うコア数／画像処理の CPU 使用率の上限 [%]（PC 全体＝全コア合計に対する割合。0=制限なし）／画像処理の優先度を下げる
        public static int CpuCores = 1, CpuLimit = 20; public static bool CpuLowPri = true;
        public static int ExFrames = 40, ExPct = 30; public static double ExTol = 3;   // V2-v26 固定角の自動除外: 直近 ExFrames 枚のうち ExPct% 以上で ±ExTol°以内に出る山を除外
        public static int CoresUsed { get { return Math.Max(1, Math.Min(CpuCores, Environment.ProcessorCount)); } }
        /// <summary>1 枚の処理に busyMs かかったとき、上限を守るために次の画像まで休む時間 [ms]。処理中は CoresUsed 個のコアを使い切ったとみなす（多めの見積り）。</summary>
        public static int ThrottleMs(double busyMs) { if (CpuLimit <= 0 || CpuLimit >= 100) return 0; double w = busyMs * CoresUsed * 100.0 / (CpuLimit * (double)Environment.ProcessorCount) - busyMs; return w < 1 ? 0 : (int)Math.Min(10000, w); }
        public static bool[] ProcOn = { true, true, true, true, false };   // NECK CROWN SHOULDER BODY TAIL（TAIL は検出方式が未定のため既定 OFF）
        static readonly string[] SrcN = { "camera", "file", "sim" }, PsN = { "auto", "manual", "filename" }, OrN = { "100", "111", "110" }, CtN = { "brightness", "edge", "ridge", "bump" }, HdN = { "off", "hold", "predict" }, MdN = { "cv", "xgx" }, XmN = { "bridge", "folder" };
        public static string File { get { return Ini.InExeDir("VisionView.ini"); } }
        static string N(double v) { return v.ToString("0.###", CultureInfo.InvariantCulture); }
        static int Idx(string[] names, string v, int def) { for (int i = 0; i < names.Length; i++) if (string.Equals(names[i], v, StringComparison.OrdinalIgnoreCase)) return i; return def; }

        public static string Serialize()
        {
            StringBuilder b = new StringBuilder(); Action<string> L = delegate (string s) { b.Append(s).Append("\r\n"); };
            L("; VisionView.ini — 晶線解析（VisionView）の設定。PullerView.exe と同じフォルダに置く（文字コード UTF-8）。設定画面の「保存」で上書きされる");
            L("[Vision]");
            L("enable=" + (VisionCfg.Enable ? 1 : 0) + "              ; 1=晶線解析を使う 0=使わない（0 のとき PullerView は単体版と同じ動作）");
            L("source=" + SrcN[VisionCfg.Source] + "            ; 画像入力元: camera（[Camera] model の装置）／file（ファイル再生）／sim（模擬カメラ。再生フォルダの画像を、実機と同じ経路で本機内から流す）");
            L("process_source=" + PsN[VisionCfg.ProcSource] + "    ; 工程の取得元: auto（VB_FERROTEC。未接続時は manual）／manual／filename（…_NECK.bmp／.jpg）");
            L("manual_process=" + VisionCfg.P[VisionCfg.Proc].Name);
            L("crystal_orientation=" + OrN[VisionCfg.Orient] + "  ; 100=4 本・90° / 111=3 本・120° / 110=2 本・180°");
            L("truth_n=" + VisionCfg.TruthN + "             ; 真偽度の測定窓 N（直近 N 回。判定対象外の画像は数えない）");
            L("ng_threshold_pct=" + VisionCfg.NgPct + "    ; 真偽度がこの値を下回ると NG（同じ値は OK）");
            L("meas_stale_sec=" + VV.StaleSec + "    ; SPC ログ用: この秒数を超えて新しい画像が届かないとき、晶線解析を「計測停止中」として記録する");
            L("judge_delay_sec=" + VisionCfg.DelaySec + "    ; 検出開始時間 [秒]。工程切替からこの時間はカウント・判定しない。ファイル再生での確認は 0 にする");
            L("tolerance_deg=" + VisionCfg.TolDeg + "        ; 期待位置の許容角度 [°]");
            L("pair_tol_deg=" + N(PairTol) + "        ; 組（pair）判定の角度差の許容 [°]");
            L("ring_aspect=" + N(Aspect) + "       ; リングの縦横比 b/a（カメラの見下ろし角で決まる。輪郭方式で使用）");
            L("pane=" + (Pane ? 1 : 0) + "                ; 1=右欄（VisionView）を開く 0=畳む（タイトル行のカメラのアイコンで切替）");
            L("display_gain=" + N(Gain) + "      ; 画面に表示する画像の明るさ補正（解析には影響しない）");
            L("display_gamma=" + N(Gamma));
            L("cpu_cores=" + CpuCores + "           ; 解析に使うコア数 1〜（PC のコア数まで）。1=並列処理しない（軽いが 1 枚の解析時間は長い）");
            L("exclude_auto_frames=" + ExFrames + " ; 固定角の自動除外: 直近この枚数で判断（15 枚たまるまでは除外しない）"); L("exclude_auto_pct=" + ExPct + "    ; このうち何 % 以上の画像で同じ角度に山が出たら固定角とみなすか"); L("exclude_auto_tol_deg=" + ExTol.ToString("0.#", CultureInfo.InvariantCulture) + " ; 同じ角度とみなす幅 ±[°]");
            L("cpu_limit_pct=" + CpuLimit + "      ; 画像処理の CPU 使用率の上限 [%]（PC 全体に対する割合）。1 枚処理するたびに休みを入れて平均をこの値以下にする。0=制限なし");
            L("cpu_low_priority=" + (CpuLowPri ? 1 : 0) + "    ; 1=画像処理の優先度を下げる（VB_FERROTEC.exe や画面操作を先に動かす）");
            L(""); L("[Camera]   ; VB_FERROTEC との接続（PullerView.ini [Host]）とは別の設定");
            L("model=" + MdN[CameraCfg.Model] + "              ; 画像処理装置の機種: cv（CV シリーズ。下の ip／port へ TCP 接続）／xgx（XG-X。[Xgx] の設定で取り込み）");
            L("ip=" + CameraCfg.Ip[0] + "." + CameraCfg.Ip[1] + "." + CameraCfg.Ip[2] + "." + CameraCfg.Ip[3]);
            L("port=" + CameraCfg.Port + "             ; 画像出力ポート番号");
            L("delimiter=" + (CameraCfg.Delimiter == 1 ? "CRLF" : "CR") + "          ; CR / CRLF（受信はどちらも受け付ける。模擬カメラの送信に使用）");
            L("camera_no=" + CameraCfg.CameraNo + "           ; 0=全カメラ 1〜4=そのカメラだけ");
            L("reconnect_sec=" + CameraCfg.ReconnectSec); L("timeout_sec=" + CameraCfg.TimeoutSec);
            L("reject_checksum=" + (CameraCfg.RejectChecksum ? 1 : 0) + "     ; 1=チェックサム不一致の画像を破棄する");
            L("raw_dump=" + (CameraCfg.RawDump ? 1 : 0) + "            ; 1=診断用に受信した生データを Log\\raw-*.bin へ保存する（接続ごとに先頭 2MB）");
            L(""); L("[Xgx]      ; XG-X からの画像取り込み（model=xgx のとき）。接続先は [Camera] の ip／port とは別");
            L("mode=" + XmN[CameraCfg.XgxMode] + "            ; bridge=直接受信（XgxBridge が Vapi.Net.dll で XG-X に接続）／folder=フォルダ監視のみ（VisionTerminal・FTP 出力が受信フォルダへ保存）");
            L("ip=" + CameraCfg.XgxIp[0] + "." + CameraCfg.XgxIp[1] + "." + CameraCfg.XgxIp[2] + "." + CameraCfg.XgxIp[3] + "       ; XG-X の IP アドレス（bridge のみ）。ポート番号の設定は無い");
            L("spool_folder=" + CameraCfg.XgxSpool + "   ; 受信フォルダ（作業用。相対は EXE 基準）。取り込んだ BMP はここから削除する。画像保存フォルダ・再生フォルダとは別にする。直接受信では ANSI で 160 バイト以内（全角は 2 バイト）。半角英数字を推奨");
            L("vapi_folder=" + CameraCfg.XgxVapi + "          ; XG-X VisionTerminal のインストール先フォルダ（Vapi.Net.dll のあるフォルダ。bridge のみ）");
            L("bridge_exe=" + CameraCfg.XgxBridgeExe + "           ; 空＝EXE フォルダの XgxBridge\\PullerView.XgxBridge.exe");
            L("stable_ms=" + CameraCfg.XgxStableMs + "         ; 書込み完了とみなす無変化時間 [ms]"); L("scan_ms=" + CameraCfg.XgxScanMs + "           ; 受信フォルダの確認間隔 [ms]（解析が終わったときは、この間隔を待たずに確認する）");
            L("skip_busy=" + (CameraCfg.SkipBusy ? 1 : 0) + "           ; 1=解析中・休止中に届いた画像は読まずに捨てる（最新の 1 枚だけ解析。捨てた画像は保存しない）／0=届いた画像をすべて読んで保存する（V2-v28 以前の動作）。CV シリーズの受信にも適用（V2-v29）");
            L("sample_ms=" + CameraCfg.XgxSampleMs + "           ; 画像採取間隔 [ms]（100 ms 単位、最大 60000）。0=連続（届いた画像をすべて解析）。100 以上=この間隔で 1 枚だけ解析し、残りは読まずに捨てる");
            L("sample_pause=" + (CameraCfg.XgxSamplePause ? 1 : 0) + "        ; 1=直接受信で sample_ms が 1000 以上のとき、1 枚受信するごとに XG-X の画像ロギングを止めて転送量も減らす／0=転送は止めず PC 側で捨てるだけ");
            L("detailed_log=" + (CameraCfg.XgxDetailed ? 1 : 0) + "        ; 1=調査用: 接続の各段階・取り込み 1 件ごとを PullerView.log に記録する");
            L(""); L("[Image]    ; 受信した画像の保存。OK／NG は判断せず 1 つのフォルダへ保存する");
            L("save=" + (CameraCfg.Save ? 1 : 0)); L("save_mode=" + (CameraCfg.SaveMode == 1 ? "thin" : "all") + "         ; all=全数 thin=間引き（save_every 枚に 1 枚）"); L("save_every=" + CameraCfg.SaveEvery);
            L("folder=" + CameraCfg.Folder + "          ; 相対は EXE 基準。ファイル名 YYYYMMDDHHMMSS_工程名.bmp／.jpg（受け取った形式のまま保存）");
            L("max_files=" + CameraCfg.MaxFiles + "          ; 最大保持枚数（0=無制限。超過分は古い順に削除）"); L("keep_days=" + CameraCfg.KeepDays + "          ; 保持日数（0=無効）"); L("cleanup_hours=" + CameraCfg.CleanupHours);
            L(""); L("[Snap]     ; 画像の保存（[Image] とは別のフォルダ。自動削除の対象外）。各フォルダに BMP と記録 snap.csv を置く");
            L("enable=" + (SnapCfg.Enable ? 1 : 0)); L("auto_ng=" + (SnapCfg.AutoNg ? 1 : 0) + "               ; 1=現在の判定基準で未検出と数えた画像を、自動で ng_folder へ保存する"); L("auto_ng_every=" + SnapCfg.AutoEvery + "         ; 自動保存の間引き: 対象の画像 N 枚につき 1 枚だけ保存する（1=すべて保存）"); L("auto_ng_partial=" + (SnapCfg.AutoPartial ? 1 : 0) + "       ; 1=部分検出（晶線の一部だけ検出）の画像も自動保存する／0=未検出の画像だけ");
            L("ng_folder=" + SnapCfg.NgFolder + "      ; 自動保存と「NGへ保存」ボタンの保存先。相対は EXE 基準"); L("ok_folder=" + SnapCfg.OkFolder + "      ; 「OKへ保存」ボタンの保存先");
            L("max_files=" + SnapCfg.MaxFiles + "         ; フォルダごとの上限枚数（0=無制限）。フルサイズ画像は 1 枚約 15 MB、1/2 サイズは約 3.7 MB");
            L("on_full=" + SnapCfg.OnFullN[SnapCfg.OnFull] + "            ; 上限に達したとき: stop（保存しない。古い画像を残す）／delete_oldest（古い画像から削除して保存）");
            L(""); L("[Playback] ; ファイル再生（source=file／sim）");
            L("folder=" + CameraCfg.PlayFolder); L("interval_ms=" + CameraCfg.PlayMs); L("loop=" + (CameraCfg.PlayLoop ? 1 : 0));
            for (int i = 0; i < VisionCfg.P.Length; i++)
            {
                VisionProcCfg p = VisionCfg.P[i]; L(""); L("[" + p.Name + "]" + (p.Decided ? "" : "   ; この工程の設定値は未定（仮の値）"));
                L("enable=" + (ProcOn[i] ? 1 : 0) + "              ; 0=この工程は晶線解析の対象外にする");
                L("contour=" + CtN[p.Contour] + "       ; brightness（輝度方式）／edge・ridge（輪郭の段差）／bump（外縁の凸部の高さ [%]。帯解析のみ）"); L("peak_max=" + p.PeakMax + "            ; 閾値を超える山がこの本数を超える画像は判定対象外にする（リング誤認などで波形が乱れているとき）。0=無効（V2-v28）"); L("peak_stable=" + p.PeakStable + "         ; 山の本数が peak_max 以下の画像がこの枚数続いてから判定に数える（V2-v28）"); L("bump_inward=" + (p.Dip ? 1 : 0) + "         ; bump のとき 1=外向きの凸と内向きのへこみの両方を検出／0=外向きの凸だけ（V2-v27）"); L("analysis=" + (p.Band ? "band" : "classic") + "        ; 輪郭方式の解析: band＝原画の解像度でリングの帯だけ解析（V2-v26。軽い）／classic＝従来の全画面解析"); L("judge=" + (p.Judge == 1 ? "pair" : "single"));
                L("seam_threshold=" + N(p.Thr)); L("seam_threshold_strong=" + N(p.ThrStrong) + "   ; pair のとき、組の強い方に必要な値");
                L("detect_range=" + N(p.R1a) + ":" + N(p.R1b) + (p.Range2 ? "," + N(p.R2a) + ":" + N(p.R2b) : "") + "   ; 検出範囲 [°]。2 区間のときは間がシールド遮蔽範囲");
                L("seam_snr=" + N(p.Snr) + "            ; ノイズ比の条件（帯解析）: 山の高さ ≧ この倍率 × ノイズ（特徴量の中央値）を要求。0=無効"); L("exclude_deg=" + (p.Ex1b > p.Ex1a ? N(p.Ex1a) + ":" + N(p.Ex1b) : "") + (p.Ex2b > p.Ex2a ? (p.Ex1b > p.Ex1a ? "," : "") + N(p.Ex2a) + ":" + N(p.Ex2b) : "") + "        ; 除外する固定角 [°]（シールドの切り欠きなど。例 38:50,120:128。空＝なし。帯解析）"); L("exclude_auto=" + (p.ExclAuto ? 1 : 0) + "        ; 1=毎回ほぼ同じ角度に出る山を自動で除外する（[Vision] exclude_auto_*）");
                L("hidden_rule=" + HdN[p.Hidden] + "      ; 未検出の画像の扱い: off／hold／predict"); L("hide_hold_sec=" + p.HoldSec); L("hide_margin_deg=" + p.MarginDeg); L("hide_lost_sec=" + p.LostSec);
                L("search_frame=" + (p.Roi ? 1 : 0) + "        ; 1=探索枠を使う（リングを探す範囲を画像の一部に限る。XG-X のように坩堝全体が写る画像で使う）");
                L("search_rect=" + N(p.Rx) + "," + N(p.Ry) + "," + N(p.Rw) + "," + N(p.Rh) + "   ; 探索枠: 左,上,幅,高さ [画像の幅・高さに対する %]");
                L("seam_score=" + (p.Score == 1 ? "sigma" : "abs") + "       ; 輝度方式の特徴量: abs＝そのままの値／sigma＝偏差（画像ごとのばらつき σ の何倍か。閾値の目安 2.5）");
                L("peak_select=" + (p.Peak == 1 ? "top" : "all") + "       ; 輝度方式の山の選び方: all＝閾値以上すべて／top＝最大の山と、そこから晶線間隔だけ離れた山だけ");
                L("partner_ratio=" + p.PartnerRatio.ToString("0.##", CultureInfo.InvariantCulture) + "    ; top のとき、相手の山に必要な値＝閾値×この倍率");
                L("sharpen=" + p.Sharp.ToString("0.##", CultureInfo.InvariantCulture) + "            ; 鮮鋭化の強さ（0=なし。1〜3 程度）。解析と表示の前に、細かい凹凸の明暗差を強める");
                L("sharpen_sigma=" + p.SharpSigma.ToString("0.##", CultureInfo.InvariantCulture) + "    ; 鮮鋭化のぼかしの大きさ [幅 1276 に縮小したときの画素]");
                L("disp_adjust=" + (p.DispAdj ? 1 : 0) + "        ; 1=この工程の画像を下の値で調整する（解析と表示の両方に効く）／0=調整しない（表示は [Vision] display_gain・display_gamma）");
                L("disp_black=" + p.DispBlack + "         ; 黒レベル 0〜254（この明るさ以下を黒にする）"); L("disp_white=" + p.DispWhite + "       ; 白レベル 1〜255（この明るさ以上を白にする）");
                L("disp_gamma=" + p.DispGamma.ToString("0.##", CultureInfo.InvariantCulture) + "         ; ガンマ 0.2〜3（1 より大きいと暗く、小さいと明るく）"); L("disp_detail=" + p.DispDetail.ToString("0.##", CultureInfo.InvariantCulture) + "        ; 凹凸強調 0〜8（0=なし。周囲との明暗差を強める）");
                L("search_auto=" + (p.RoiAuto ? 1 : 0) + "         ; 1=枠の中でメニスカスを自動検出し、その周辺を解析する／0=枠そのものを解析する");
            }
            return b.ToString();
        }
        public static void Save() { string s = Serialize(); System.IO.File.WriteAllText(File, s, new UTF8Encoding(true)); Loaded = s; M.Log("VisionView.ini 保存"); }
        /// <summary>設定画面で値が変わっていれば保存する。戻り値 true＝保存した。</summary>
        public static bool SaveIfChanged() { if (Serialize() == Loaded) return false; Save(); return true; }

        public static void Load()
        {
            try
            {
                if (!System.IO.File.Exists(File)) { Loaded = Serialize(); M.Log("VisionView.ini なし: 既定値を使用 (" + File + ")"); return; }
                Ini ini = Ini.Load(File); Dictionary<string, string> d = ini.Section("Vision"); int iv; double dv;
                Func<Dictionary<string, string>, string, string> V = delegate (Dictionary<string, string> sec, string k) { string v; if (!sec.TryGetValue(k, out v)) return null; int c = v.IndexOf(';'); if (c >= 0) v = v.Substring(0, c); return v.Trim(); };
                Func<Dictionary<string, string>, string, int, int, int, int> I = delegate (Dictionary<string, string> sec, string k, int def, int lo, int hi) { string v = V(sec, k); int x; return v != null && int.TryParse(v, out x) && x >= lo && x <= hi ? x : def; };
                Func<Dictionary<string, string>, string, double, double> Dn = delegate (Dictionary<string, string> sec, string k, double def) { string v = V(sec, k); double x; return v != null && double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out x) ? x : def; };
                VisionCfg.Enable = I(d, "enable", VisionCfg.Enable ? 1 : 0, 0, 1) == 1; VisionCfg.Source = Idx(SrcN, V(d, "source"), VisionCfg.Source); VisionCfg.ProcSource = Idx(PsN, V(d, "process_source"), VisionCfg.ProcSource);
                string mp = V(d, "manual_process"); for (int i = 0; i < VisionCfg.P.Length; i++) if (string.Equals(VisionCfg.P[i].Name, mp, StringComparison.OrdinalIgnoreCase)) VisionCfg.Proc = i;
                VisionCfg.Orient = Idx(OrN, V(d, "crystal_orientation"), VisionCfg.Orient); VisionCfg.TruthN = I(d, "truth_n", VisionCfg.TruthN, 1, 1000); VisionCfg.NgPct = I(d, "ng_threshold_pct", VisionCfg.NgPct, 0, 100);
                VisionCfg.DelaySec = I(d, "judge_delay_sec", VisionCfg.DelaySec, 0, 86400); VV.StaleSec = I(d, "meas_stale_sec", VV.StaleSec, 1, 86400); VisionCfg.TolDeg = I(d, "tolerance_deg", VisionCfg.TolDeg, 1, 45); PairTol = Dn(d, "pair_tol_deg", PairTol); Aspect = Dn(d, "ring_aspect", Aspect); if (Aspect < 0.3 || Aspect > 1.5) Aspect = 0.93;
                Pane = I(d, "pane", Pane ? 1 : 0, 0, 1) == 1; Gain = Dn(d, "display_gain", Gain); Gamma = Dn(d, "display_gamma", Gamma); if (Gain <= 0) Gain = 1; if (Gamma <= 0) Gamma = 1; ExFrames = I(d, "exclude_auto_frames", ExFrames, 15, 1000); ExPct = I(d, "exclude_auto_pct", ExPct, 5, 100); ExTol = Math.Max(0.5, Math.Min(15, Dn(d, "exclude_auto_tol_deg", ExTol))); CpuCores = I(d, "cpu_cores", CpuCores, 1, 64); CpuLimit = I(d, "cpu_limit_pct", CpuLimit, 0, 100); CpuLowPri = I(d, "cpu_low_priority", CpuLowPri ? 1 : 0, 0, 1) == 1;
                d = ini.Section("Camera"); string ip = V(d, "ip"); IPAddress a; if (ip != null && IPAddress.TryParse(ip, out a) && a.AddressFamily == AddressFamily.InterNetwork) { byte[] ab = a.GetAddressBytes(); for (int i = 0; i < 4; i++) CameraCfg.Ip[i] = ab[i]; }
                CameraCfg.Port = I(d, "port", CameraCfg.Port, 1, 65535); string dl = V(d, "delimiter"); if (dl != null) CameraCfg.Delimiter = dl.Replace("+", "").ToUpperInvariant() == "CRLF" ? 1 : 0; CameraCfg.CameraNo = I(d, "camera_no", CameraCfg.CameraNo, 0, 4);
                CameraCfg.ReconnectSec = I(d, "reconnect_sec", CameraCfg.ReconnectSec, 1, 3600); CameraCfg.TimeoutSec = I(d, "timeout_sec", CameraCfg.TimeoutSec, 1, 600); CameraCfg.RejectChecksum = I(d, "reject_checksum", CameraCfg.RejectChecksum ? 1 : 0, 0, 1) == 1; CameraCfg.RawDump = I(d, "raw_dump", CameraCfg.RawDump ? 1 : 0, 0, 1) == 1;
                string md = V(d, "model"); CameraCfg.Model = Idx(MdN, md, CameraCfg.Model);
                d = ini.Section("Xgx"); CameraCfg.XgxMode = Idx(XmN, V(d, "mode"), CameraCfg.XgxMode); ip = V(d, "ip"); if (ip != null && IPAddress.TryParse(ip, out a) && a.AddressFamily == AddressFamily.InterNetwork) { byte[] ab = a.GetAddressBytes(); for (int i = 0; i < 4; i++) CameraCfg.XgxIp[i] = ab[i]; }
                string xs = V(d, "spool_folder"); if (!string.IsNullOrEmpty(xs)) CameraCfg.XgxSpool = xs; xs = V(d, "vapi_folder"); if (xs != null) CameraCfg.XgxVapi = xs; xs = V(d, "bridge_exe"); if (xs != null) CameraCfg.XgxBridgeExe = xs;
                { int ss = I(d, "sample_sec", -1, -1, 60); if (ss >= 0) CameraCfg.XgxSampleMs = ss * 1000; }   // V2-v18 の秒指定（sample_ms があればそちらを優先）
                CameraCfg.XgxSampleMs = I(d, "sample_ms", Math.Min(60000, CameraCfg.XgxSampleMs), 0, 60000) / 100 * 100; CameraCfg.XgxSamplePause = I(d, "sample_pause", CameraCfg.XgxSamplePause ? 1 : 0, 0, 1) == 1;
                CameraCfg.XgxStableMs = I(d, "stable_ms", CameraCfg.XgxStableMs, 0, 60000); CameraCfg.XgxScanMs = I(d, "scan_ms", CameraCfg.XgxScanMs, 20, 60000); CameraCfg.SkipBusy = I(d, "skip_busy", CameraCfg.SkipBusy ? 1 : 0, 0, 1) == 1; if (CameraCfg.XgxStableMs == 100 && CameraCfg.XgxScanMs == 50) { CameraCfg.XgxScanMs = 250; M.Log("VisionView: scan_ms が旧既定値（50）のため、新しい既定値（250）に置き換えました"); } if (CameraCfg.XgxStableMs == 1000 && CameraCfg.XgxScanMs == 500) { CameraCfg.XgxStableMs = 100; CameraCfg.XgxScanMs = 250; M.Log("VisionView: stable_ms／scan_ms が旧既定値（1000／500）のため、新しい既定値（100／250）に置き換えました"); } CameraCfg.XgxDetailed = I(d, "detailed_log", CameraCfg.XgxDetailed ? 1 : 0, 0, 1) == 1;
                d = ini.Section("Image"); CameraCfg.Save = I(d, "save", CameraCfg.Save ? 1 : 0, 0, 1) == 1; string sm = V(d, "save_mode"); if (sm != null) CameraCfg.SaveMode = sm.ToLowerInvariant() == "thin" ? 1 : 0; CameraCfg.SaveEvery = I(d, "save_every", CameraCfg.SaveEvery, 1, 100000);
                string fo = V(d, "folder"); if (!string.IsNullOrEmpty(fo)) CameraCfg.Folder = fo; CameraCfg.MaxFiles = I(d, "max_files", CameraCfg.MaxFiles, 0, 10000000); CameraCfg.KeepDays = I(d, "keep_days", CameraCfg.KeepDays, 0, 36500); CameraCfg.CleanupHours = I(d, "cleanup_hours", CameraCfg.CleanupHours, 1, 1000);
                d = ini.Section("Snap"); SnapCfg.Enable = I(d, "enable", SnapCfg.Enable ? 1 : 0, 0, 1) == 1; SnapCfg.AutoNg = I(d, "auto_ng", SnapCfg.AutoNg ? 1 : 0, 0, 1) == 1; SnapCfg.AutoEvery = I(d, "auto_ng_every", SnapCfg.AutoEvery, 1, 100000); SnapCfg.AutoPartial = I(d, "auto_ng_partial", SnapCfg.AutoPartial ? 1 : 0, 0, 1) == 1; fo = V(d, "ng_folder"); if (!string.IsNullOrEmpty(fo)) SnapCfg.NgFolder = fo; fo = V(d, "ok_folder"); if (!string.IsNullOrEmpty(fo)) SnapCfg.OkFolder = fo; SnapCfg.MaxFiles = I(d, "max_files", SnapCfg.MaxFiles, 0, 10000000); SnapCfg.OnFull = Idx(SnapCfg.OnFullN, V(d, "on_full"), SnapCfg.OnFull); /* 設定画面: ログ設定タブ */ VisionSnap.Recount();
                d = ini.Section("Playback"); fo = V(d, "folder"); if (!string.IsNullOrEmpty(fo)) CameraCfg.PlayFolder = fo; CameraCfg.PlayMs = I(d, "interval_ms", CameraCfg.PlayMs, 50, 600000); CameraCfg.PlayLoop = I(d, "loop", CameraCfg.PlayLoop ? 1 : 0, 0, 1) == 1;
                for (int i = 0; i < VisionCfg.P.Length; i++)
                {
                    VisionProcCfg p = VisionCfg.P[i]; d = ini.Section(p.Name); ProcOn[i] = I(d, "enable", ProcOn[i] ? 1 : 0, 0, 1) == 1; p.Contour = Idx(CtN, V(d, "contour"), p.Contour); string jg = V(d, "judge"); if (jg != null) p.Judge = jg.ToLowerInvariant() == "pair" ? 1 : 0;
                    { p.Dip = I(d, "bump_inward", p.Dip ? 1 : 0, 0, 1) == 1; p.PeakMax = I(d, "peak_max", p.PeakMax, 0, 100); p.PeakStable = I(d, "peak_stable", p.PeakStable, 1, 100); string an = V(d, "analysis"); if (an != null) p.Band = an.Trim().ToLowerInvariant() != "classic"; p.Snr = Math.Max(0, Math.Min(1000, Dn(d, "seam_snr", p.Snr))); p.ExclAuto = I(d, "exclude_auto", p.ExclAuto ? 1 : 0, 0, 1) == 1; string ex = V(d, "exclude_deg"); if (ex != null) { p.Ex1a = p.Ex1b = p.Ex2a = p.Ex2b = 0; int en = 0; foreach (string part in ex.Split(new char[] { ',' })) { string[] ab = part.Split(new char[] { ':' }); double lo, hi; if (ab.Length == 2 && double.TryParse(ab[0].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out lo) && double.TryParse(ab[1].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out hi) && hi > lo) { if (en == 0) { p.Ex1a = lo; p.Ex1b = hi; } else if (en == 1) { p.Ex2a = lo; p.Ex2b = hi; } en++; } } } }
                    p.Thr = Dn(d, "seam_threshold", p.Thr); p.ThrStrong = Dn(d, "seam_threshold_strong", p.ThrStrong); p.Hidden = Idx(HdN, V(d, "hidden_rule"), p.Hidden); p.HoldSec = I(d, "hide_hold_sec", p.HoldSec, 0, 3600); p.MarginDeg = I(d, "hide_margin_deg", p.MarginDeg, 0, 45); p.LostSec = I(d, "hide_lost_sec", p.LostSec, 0, 3600);
                    { string sv = V(d, "seam_score"); if (sv != null) p.Score = sv.Trim().ToLowerInvariant() == "sigma" ? 1 : 0; else if (p.Contour == 0 && V(d, "seam_threshold") != null) { p.Thr = 2.5; M.Log("VisionView: [" + p.Name + "] に seam_score が無いため（V2-v14 以前の INI）、偏差方式の既定値（seam_score=sigma、peak_select=top、seam_threshold=2.5）にしました"); } sv = V(d, "peak_select"); if (sv != null) p.Peak = sv.Trim().ToLowerInvariant() == "top" ? 1 : 0; p.PartnerRatio = Math.Max(0.1, Math.Min(1.0, Dn(d, "partner_ratio", p.PartnerRatio))); } p.Sharp = Math.Max(0, Math.Min(10, Dn(d, "sharpen", p.Sharp))); p.SharpSigma = Math.Max(0.3, Math.Min(20, Dn(d, "sharpen_sigma", p.SharpSigma))); p.DispAdj = I(d, "disp_adjust", p.DispAdj ? 1 : 0, 0, 1) == 1; p.DispBlack = I(d, "disp_black", p.DispBlack, 0, 254); p.DispWhite = I(d, "disp_white", p.DispWhite, 1, 255); if (p.DispWhite <= p.DispBlack) p.DispWhite = Math.Min(255, p.DispBlack + 1); p.DispGamma = Math.Max(0.2, Math.Min(3, Dn(d, "disp_gamma", p.DispGamma))); p.DispDetail = Math.Max(0, Math.Min(8, Dn(d, "disp_detail", p.DispDetail))); p.Roi = I(d, "search_frame", p.Roi ? 1 : 0, 0, 1) == 1; p.RoiAuto = I(d, "search_auto", p.RoiAuto ? 1 : 0, 0, 1) == 1; string sr = V(d, "search_rect");
                    if (!string.IsNullOrEmpty(sr)) { string[] q = sr.Split(new char[] { ',' }); double[] v = new double[4]; bool okr = q.Length == 4; for (int k = 0; okr && k < 4; k++) okr = double.TryParse(q[k].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out v[k]) && v[k] >= 0 && v[k] <= 100; if (okr && v[2] >= 1 && v[3] >= 1) { p.Rx = v[0]; p.Ry = v[1]; p.Rw = v[2]; p.Rh = v[3]; } }
                    string rg = V(d, "detect_range");
                    if (!string.IsNullOrEmpty(rg))
                    {
                        string[] parts = rg.Split(new char[] { ',' }); List<double[]> rs = new List<double[]>();
                        foreach (string part in parts) { string[] ab = part.Split(new char[] { ':' }); double lo, hi; if (ab.Length == 2 && double.TryParse(ab[0].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out lo) && double.TryParse(ab[1].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out hi) && hi > lo) rs.Add(new double[] { lo, hi }); }
                        if (rs.Count >= 1) { p.R1a = rs[0][0]; p.R1b = rs[0][1]; p.Range2 = rs.Count >= 2; if (p.Range2) { p.R2a = rs[1][0]; p.R2b = rs[1][1]; } }
                    }
                }
                Loaded = Serialize(); M.Log("VisionView.ini 読込: enable=" + VisionCfg.Enable + " source=" + SrcN[VisionCfg.Source] + " model=" + MdN[CameraCfg.Model] + " process_source=" + PsN[VisionCfg.ProcSource]);
            }
            catch (Exception ex) { M.Log("VisionView.ini 読込失敗: " + ex.Message); }
        }
    }

    /// <summary>「シールドで隠れている場合は判定しない」ルール（hold／predict）。Python 参照実装 hidden_rule.py の移植。</summary>
    public class HiddenRule
    {
        readonly double[][] ranges; readonly bool predict; readonly double hold, margin, period, lost; const int Hist = 12;
        readonly List<double[]> obs = new List<double[]>(); public double? Last; double? t0;
        public HiddenRule(double[][] ranges, bool predict, double holdSec, double margin, double period, double lostSec) { this.ranges = ranges; this.predict = predict; hold = holdSec; this.margin = margin; this.period = period; lost = lostSec; }
        bool InRange(double phi)
        {
            for (int k = -2; k < 5; k++) { double a = phi + period * k; foreach (double[] r in ranges) if (r[0] + margin <= a && a <= r[1] - margin) return true; }
            return false;
        }
        /// <summary>直近の検出から晶線の位置を推算する（0〜period の角度）。推算できないときは null。</summary>
        public double? Predict(double t)
        {
            int n0 = Math.Max(0, obs.Count - Hist), n = obs.Count - n0; if (n < 4) return null;
            double bR = -1, bW = 0, bP = 0;
            for (int i = 0; i < 4500; i++)
            {   // 見かけの回転速度 [°/s]（撮影間隔による折返しを含む）
                double w = -45 + i * 0.02, c = 0, s = 0;
                for (int k = n0; k < obs.Count; k++) { double ph = (obs[k][1] - w * obs[k][0]) * 360.0 / period * Math.PI / 180; c += Math.Cos(ph); s += Math.Sin(ph); }
                c /= n; s /= n; double R = Math.Sqrt(c * c + s * s);
                if (bR < 0 || R > bR + 1e-9 || (Math.Abs(R - bR) <= 1e-9 && Math.Abs(w) < Math.Abs(bW))) { bR = R; bW = w; bP = Math.Atan2(s, c) * 180 / Math.PI * period / 360.0; }
            }
            if (bR < 0.9) return null;
            double v = (bP + bW * t) % period; return v < 0 ? v + period : v;
        }
        /// <summary>戻り値: 'D' 検出／'N' 未検出（NG として数える）／'S' 判定対象外。</summary>
        public char Update(double t, List<double> degs)
        {
            if (t0 == null) t0 = t;
            if (degs.Count > 0) { foreach (double d in degs) obs.Add(new double[] { t, d }); if (obs.Count > 200) obs.RemoveRange(0, obs.Count - 200); Last = t; return 'D'; }
            double rf = Last != null ? Last.Value : t0.Value;
            if (predict && Last != null && t - Last.Value <= lost) { double? phi = Predict(t); if (phi != null) return InRange(phi.Value) ? 'N' : 'S'; }
            return t - rf <= hold ? 'S' : 'N';
        }
    }

    /// <summary>画面に出す 1 枚分の結果。</summary>
    public class VFrame
    {
        public Bitmap Disp; public byte[] Raw; /* 受信したままの BMP（OK_SNAP／NG_SNAP への保存用。最新の 1 枚だけ保持） */ public bool AutoNg, SavedOk, SavedNg; public string Calc = ""; /* 計算経過（V2-v16） */ public int Meas, HitN; /* この画像で数えた晶線の数（期待）と、そのうち検出できた数 */ public bool Framed, Located, Sharpened; public Rectangle Win; /* 探索枠を使ったとき: 解析した切り出し範囲（元画像の画素）。R と Disp の座標はこの切り出しの中の座標 */ /* AutoNg＝現在の判定基準で未検出と数えた画像（NG_SNAP への自動保存の対象） */ public VResult R; public string Name = ""; public DateTime Time; public int Proc = -1; public string ProcName = ""; public char St = ' '; public string Comment = ""; public double HiddenDeg = double.NaN; public double DispScale = 1;
    }

    /// <summary>SPC 判定ログ（DataLog）へ渡す晶線解析の 1 行分。Stop: ""=計測中 OFF=機能 OFF PROC=対象外工程 WAIT=検出開始待ち・判定回数不足 SHIELD=シールド遮蔽 UNSTABLE=山が多すぎる・波形の安定待ち NOIMAGE=画像が届かない。</summary>
    public struct VisionLogRow { public string State, Stop; public bool Meas; public double Conf, ConfHold; public int Ng, NgHold, Hit, Cnt; }

    /// <summary>VisionView の実行部（静的）。</summary>
    public static class VV
    {
        public static readonly object Lk = new object();
        public static VFrame Cur;                                         // 最新の 1 枚（Lk で保護）
        // ---- SPC 判定ログ用（V2-v17）: 最後の画像を数えたか、最後に得た真偽度・NG（計測停止中も保持。工程が変わっても消さない）
        public static bool LogTest;   // --vision-test（解析スレッド無し）でも値を確認できるようにする
        public static int StaleSec = 60; static string frameStop = "NOIMAGE"; static DateTime frameAt = DateTime.MinValue; static double holdConf = double.NaN; static int holdNg = -1;
        public static VisionLogRow LogRow(DateTime now)
        {
            lock (Lk)
            {
                VisionLogRow r = new VisionLogRow(); r.State = Judge; r.Hit = Hit; r.Cnt = Cnt; r.Conf = Conf; r.Ng = Judge == "NG" ? 1 : Judge == "OK" ? 0 : -1; r.ConfHold = holdConf; r.NgHold = holdNg;
                r.Stop = !VisionCfg.Enable || (worker == null && !LogTest) ? "OFF" : frameAt == DateTime.MinValue || (now - frameAt).TotalSeconds > Math.Max(StaleSec, CameraCfg.Model != 0 ? CameraCfg.XgxSampleMs / 500 + 10 : 0) ? "NOIMAGE" : frameStop != "" ? frameStop : double.IsNaN(Conf) ? "WAIT" : "";
                r.Meas = r.Stop == ""; return r;
            }
        }
        public static string Judge = "OFF";                               // WAIT／OK／NG／OFF（対象外・機能 OFF）
        public static double Conf = double.NaN; public static int Hit, Cnt; public static long Frames, Dropped; public static double LastMs;
        public static readonly List<char> Hist = new List<char>(); public static readonly List<double> ConfHist = new List<double>(); public const int HistN = 15;
        public static Control Ui; public static string SrcStatus = ""; public static bool CamConnected; public static string TestMsg = "";
        public static readonly string[] ProcNames = { "NECK", "CROWN", "SHOULDER", "BODY", "TAIL" };

        // ---- 判定の状態（工程ごとにリセット）
        static HiddenRule hr, hrShow; static List<bool> q = new List<bool>(); static double? lastDet; static bool lostFlag; static int curProc = -2; static double tAcc; static DateTime prevTime = DateTime.MinValue;
        static double Pitch { get { return VisionCfg.Orient == 1 ? 120.0 : VisionCfg.Orient == 2 ? 180.0 : 90.0; } }
        public static double[][] Ranges(VisionProcCfg p) { return p.Range2 ? new double[][] { new double[] { p.R1a, p.R1b }, new double[] { p.R2a, p.R2b } } : new double[][] { new double[] { p.R1a, p.R1b } }; }
        public static VParam Param(VisionProcCfg p) { VParam c = new VParam(); c.Contour = p.Contour; c.Pair = p.Judge == 1; c.Thr = p.Thr; c.ThrStrong = p.ThrStrong; c.Expect = Pitch; c.PairTol = VisionIni.PairTol; c.Aspect = VisionIni.Aspect; c.Ranges = Ranges(p); c.Sigma = p.Score == 1; c.Top = p.Peak == 1; c.PartnerRatio = p.PartnerRatio; c.Band = p.Band || p.Contour == 3; c.Dip = p.Dip; c.Snr = p.Snr; { List<double[]> ex = new List<double[]>(); if (p.Ex1b > p.Ex1a) ex.Add(new double[] { p.Ex1a, p.Ex1b }); if (p.Ex2b > p.Ex2a) ex.Add(new double[] { p.Ex2a, p.Ex2b }); c.Exclude = ex.ToArray(); } return c; }
        // V2-v26 帯解析: 工程ごとの前回のリング（追従）と、固定角の自動除外の履歴。工程が切り替わったら捨てる
        static readonly VTrack[] Trk = { new VTrack(), new VTrack(), new VTrack(), new VTrack(), new VTrack() }; static readonly VFixed[] Fxd = { new VFixed(), new VFixed(), new VFixed(), new VFixed(), new VFixed() }; static volatile bool bandReset;
        static VResult AnalyzeBandFrame(byte[] px, int off, int w, int h, int stride, bool bu, int bpp, int proc)
        {
            if (bandReset) { bandReset = false; for (int i = 0; i < Trk.Length; i++) { Trk[i].Reset(); Fxd[i].Reset(); } }
            VisionProcCfg p = VisionCfg.P[proc]; VParam c = Param(p); VResult r = VisionAnalyzer.AnalyzeBand(px, off, w, h, stride, bu, bpp, c, Trk[proc]);
            if (p.ExclAuto && r.Valid)
            {
                VFixed fx = Fxd[proc]; fx.Frames = VisionIni.ExFrames; fx.Pct = VisionIni.ExPct; fx.Tol = VisionIni.ExTol; List<double> dg = new List<double>(); foreach (VSeam sm in r.Seams) dg.Add(sm.Deg);
                List<double> fixedDeg = fx.Update(dg); if (fixedDeg.Count > 0) { r.Removed += r.Seams.RemoveAll(delegate (VSeam sm) { return fixedDeg.Contains(sm.Deg); }); VisionAnalyzer.Rejudge(r, c); }
            }
            return r;
        }
        static int stableRun;   // 山の本数が peak_max 以下の画像が続いた枚数（V2-v28）
        static void ResetJudge(int proc)
        {
            bandReset = true; curProc = proc; stableRun = 0; q = new List<bool>(); lastDet = null; lostFlag = false; tAcc = 0; prevTime = DateTime.MinValue; Hist.Clear(); ConfHist.Clear(); Conf = double.NaN; Hit = Cnt = 0;
            if (proc >= 0) { VisionProcCfg p = VisionCfg.P[proc]; double[][] rg = Ranges(p); hr = new HiddenRule(rg, p.Hidden == 2, p.Hidden == 0 ? -1.0 : p.HoldSec, p.MarginDeg, Pitch, p.LostSec); hrShow = new HiddenRule(rg, true, 0, 0, Pitch, p.LostSec); Judge = "WAIT"; }
            else { hr = hrShow = null; Judge = "OFF"; }
        }
        /// <summary>現在の工程（0=NECK … 4=TAIL、−1=対象外）。nameProc はファイル名から取った工程名（無ければ null）。</summary>
        public static int CurrentProc(string nameProc)
        {
            if (VisionCfg.ProcSource == 2 && nameProc != null) { int k = Array.IndexOf(ProcNames, nameProc.ToUpperInvariant()); if (k >= 0) return k; }
            if (VisionCfg.ProcSource == 0 && M.DataOk && !M.Sim) return Array.IndexOf(ProcNames, M.Procs[M.Proc]);   // VB_FERROTEC の工程（NECK〜TAIL 以外は −1＝対象外）
            return VisionCfg.Proc;
        }
        static string Dev { get { return EventLog.Dev(); } }
        static readonly List<PvEvent> evq = new List<PvEvent>();
        // イベントは解析スレッドで作り、画面スレッドで EventLog へ渡す（EventLog.Added が画面を描き直すため）
        static void Ev(string text, int tone, string proc) { PvEvent e = new PvEvent(); e.Time = DateTime.Now; e.Text = text; e.Proc = proc; e.X = M.CurX; e.LenAxis = M.LengthAxis; e.Tone = tone; lock (evq) evq.Add(e); }
        public static void FlushEvents() { PvEvent[] a; lock (evq) { a = evq.ToArray(); evq.Clear(); } foreach (PvEvent e in a) EventLog.Add(e); }
        public static string JudgeText(string j) { return j == "OK" ? "OK" : j == "NG" ? "NG" : j == "WAIT" ? Lx.T("待機", "Wait", "待机") : Lx.T("対象外", "N/A", "对象外"); }

        /// <summary>1 枚分の判定（Python 参照実装 vision_judge.py と同じ数え方）。</summary>
        static void JudgeFrame(VFrame f, int interval)
        {
            int proc = f.Proc; if (proc != curProc) ResetJudge(proc);
            frameAt = DateTime.Now; frameStop = "PROC";
            if (proc < 0) { f.Comment = Lx.T("この工程は晶線解析の対象外です", "This process is not subject to seam analysis", "该工序不在晶线解析范围内"); return; }
            VisionProcCfg p = VisionCfg.P[proc]; string pn = p.Name;
            // 時刻: 画像の時刻を使う。再生の折返しなどで時刻が戻ったときは再生間隔だけ進める
            if (prevTime != DateTime.MinValue) { double dt = (f.Time - prevTime).TotalSeconds; if (dt < 0 || dt > 3600) dt = interval / 1000.0; tAcc += dt; }
            prevTime = f.Time; double t = tAcc;
            List<VSeam> seams = (f.R != null && f.R.Valid && f.R.Detected) ? f.R.Seams : new List<VSeam>(); List<double> degs = new List<double>(); foreach (VSeam s in seams) degs.Add(s.Deg);
            // V2-v28: 閾値を超える山が多すぎる画像（リング誤認などで波形が乱れている）は判定対象外。本数が収まった画像が続いてから数える
            int npk = f.R != null && f.R.Valid ? f.R.Seams.Count : 0; bool unstable = false;
            if (p.PeakMax > 0 && f.R != null && f.R.Valid)
            {
                if (npk > p.PeakMax) stableRun = 0; else if (stableRun < 1000) stableRun++;
                unstable = stableRun < Math.Max(1, p.PeakStable);
                if (unstable) { f.R.Detected = false; f.R.P1 = f.R.P2 = null; seams = new List<VSeam>(); degs.Clear(); }
            }
            // シールドの陰の晶線の位置（表示用の推算）
            f.HiddenDeg = double.NaN;
            if (!unstable && p.Range2 && degs.Count == 0 && hrShow.Last != null) { double? phi = hrShow.Predict(t); if (phi != null) for (int k = -2; k < 5; k++) { double a = phi.Value + Pitch * k; if (a >= p.R1b && a <= p.R2a) { f.HiddenDeg = a; break; } } }
            if (!unstable) hrShow.Update(t, degs);
            char st = unstable ? 'U' : hr.Update(t, degs); f.St = st; int meas = 0, hit = 0; string expS = ""; bool counting = t >= VisionCfg.DelaySec; double margin = p.MarginDeg, tol = VisionCfg.TolDeg; double[][] rg = Ranges(p);
            int secs = (int)Math.Round(t - (lastDet != null ? lastDet.Value : 0));
            if (st == 'D')
            {
                VSeam s0 = seams[0]; foreach (VSeam s in seams) if (s.D > s0.D) s0 = s;
                List<double> exp = new List<double>(); exp.Add(s0.Deg);
                foreach (int k in new int[] { -3, -2, -1, 1, 2, 3 }) { double a = s0.Deg + Pitch * k; bool inr = false; foreach (double[] r in rg) if (r[0] + margin <= a && a <= r[1] - margin) inr = true; if (inr) exp.Add(a); }
                meas = exp.Count; foreach (double e in exp) expS += (expS.Length > 0 ? "・" : "") + Math.Round(e).ToString("0") + "°"; foreach (double e in exp) { bool any = false; foreach (VSeam s in seams) if (Math.Abs(s.Deg - e) <= tol) any = true; if (any) hit++; }
                StringBuilder ds = new StringBuilder(); foreach (VSeam s in seams) { if (ds.Length > 0) ds.Append("・"); ds.Append(Math.Round(s.Deg).ToString("0") + "°"); }
                f.Comment = Lx.T("晶線を検出しました（" + ds + "）", "Seam line detected (" + ds + ")", "已检出晶线（" + ds + "）");
                if (lostFlag) { Ev(Dev + Lx.T(pn + "の晶線を再び検出しました。", pn + ": the seam line has been detected again.", pn + "再次检出晶线。"), 0, pn); lostFlag = false; }
                lastDet = t;
            }
            else if (st == 'N')
            {
                meas = 1; f.Comment = Lx.T("検出範囲内で晶線を検出できません", "No seam line detected within the detection range", "检出范围内未检出晶线");
                if (!lostFlag && p.Hidden != 0)
                {
                    bool miss = p.Hidden == 2 && lastDet != null && t - lastDet.Value <= p.HoldSec;
                    Ev(Dev + (miss ? Lx.T(pn + "の晶線が検出範囲内にあるはずですが、検出できません。未検出として数えます。", pn + ": the seam line should be within the detection range but was not detected. Counting it as not detected.", pn + "的晶线应在检出范围内，但未检出。按未检出计数。")
                                   : Lx.T(pn + "の晶線を" + secs + "秒間検出できていません。シールドによる判定対象外の時間を超えたため、未検出として数えます。", pn + ": no seam line has been detected for " + secs + " s. The heat-shield exclusion time has passed, so images are now counted as not detected.", pn + "已连续" + secs + "秒未检出晶线。已超过热屏遮挡的不判定时间，开始按未检出计数。")), 1, pn);
                    lostFlag = true;
                }
            }
            else if (st == 'U') f.Comment = npk > p.PeakMax ? Lx.T("閾値を超える山が多すぎるため判定していません（" + npk + " 本。上限 " + p.PeakMax + " 本）", "Not judged: too many peaks above the threshold (" + npk + ", limit " + p.PeakMax + ")", "超过阈值的峰过多，暂不判定（" + npk + " 个，上限 " + p.PeakMax + " 个）")
                                                            : Lx.T("波形が安定するのを待っています（" + stableRun + "/" + p.PeakStable + " 枚）", "Waiting for the waveform to stabilise (" + stableRun + "/" + p.PeakStable + " images)", "等待波形稳定（" + stableRun + "/" + p.PeakStable + " 张）");
            else f.Comment = lastDet != null ? Lx.T("晶線がシールドに隠れているため判定していません（最後の検出から " + secs + " 秒）", "Not judged: the seam line is behind the heat shield (" + secs + " s since last detection)", "晶线被热屏遮挡，暂不判定（距上次检出 " + secs + " 秒）")
                                             : Lx.T("晶線がシールドに隠れているため判定していません（検出待ち " + secs + " 秒）", "Not judged: the seam line is behind the heat shield (waiting for detection, " + secs + " s)", "晶线被热屏遮挡，暂不判定（等待检出 " + secs + " 秒）");
            f.Meas = meas; f.HitN = hit; bool partial = st == 'D' && hit < meas;
            f.AutoNg = counting && meas > 0 && hit < meas && (!partial || SnapCfg.AutoPartial);   // 判定に数えた画像のうち、あるはずの晶線を検出できなかったもの（待機中・シールド遮蔽・対象外工程は含まない）
            if (counting && meas > 0) { for (int i = 0; i < meas; i++) q.Add(i < hit); int n = Math.Max(1, VisionCfg.TruthN); if (q.Count > n) q.RemoveRange(0, q.Count - n); }
            if (!counting) { int rem = (int)Math.Ceiling(VisionCfg.DelaySec - t); string ts = (rem / 60) + ":" + (rem % 60).ToString("00"); f.Comment = Lx.T("待機中（検出開始まで残り " + ts + "）", "Waiting (" + ts + " until judgement starts)", "待机中（距检出开始还有 " + ts + "）") + "　" + f.Comment; }
            int h = 0; foreach (bool b in q) if (b) h++; Hit = h; Cnt = q.Count; Conf = q.Count > 0 ? 100.0 * h / q.Count : double.NaN;
            string nw = Judge; if (q.Count >= Math.Max(1, VisionCfg.TruthN)) nw = Conf >= VisionCfg.NgPct ? "OK" : "NG";   // N 回に満たない間は途中値のみ（NG 判定しない）
            if (nw != Judge)
            {
                string cf = Conf.ToString("0"), th = VisionCfg.NgPct.ToString();
                if (Judge == "WAIT" && nw == "OK") Ev(Dev + Lx.T(pn + "の晶線判定を開始しました。真偽度は" + cf + "%です。", pn + ": seam-line judgment has started. Confidence is " + cf + "%.", pn + "的晶线判定已开始。真伪度为" + cf + "%。"), 3, pn);
                else if (nw == "NG") Ev(Dev + Lx.T(pn + "の晶線の真偽度が" + cf + "%に下がりました。閾値" + th + "%を下回っています（検出" + Hit + "回／測定" + Cnt + "回）。", pn + ": seam-line confidence has dropped to " + cf + "%, below the " + th + "% threshold (" + Hit + " detected / " + Cnt + " measured).", pn + "的晶线真伪度已降到" + cf + "%，低于阈值" + th + "%（检出" + Hit + "次／测定" + Cnt + "次）。"), 2, pn);
                else Ev(Dev + Lx.T(pn + "の晶線の真偽度が" + cf + "%に戻りました（検出" + Hit + "回／測定" + Cnt + "回）。", pn + ": seam-line confidence has returned to " + cf + "% (" + Hit + " detected / " + Cnt + " measured).", pn + "的晶线真伪度已恢复到" + cf + "%（检出" + Hit + "次／测定" + Cnt + "次）。"), 3, pn);
                Judge = nw;
            }
            {   // 計算経過（V2-v16）: この画像で数えた晶線 → 直近 N 回の集計 → 判定
                int nn = Math.Max(1, VisionCfg.TruthN); string now, tot;
                if (st == 'D') now = Lx.T("今回 " + hit + "/" + meas + "本（期待 " + expS + "）", "This image " + hit + "/" + meas + " (expected " + expS + ")", "本次 " + hit + "/" + meas + "条（预期 " + expS + "）");
                else if (st == 'N') now = Lx.T("今回 0/1本（未検出）", "This image 0/1 (not detected)", "本次 0/1条（未检出）");
                else if (st == 'U') now = Lx.T("今回 数えない（山が多すぎる・安定待ち）", "This image not counted (too many peaks / stabilising)", "本次不计数（峰过多・等待稳定）");
                else now = Lx.T("今回 数えない（シールド遮蔽）", "This image not counted (shield)", "本次不计数（热屏遮挡）");
                if (!counting) tot = Lx.T("待機中のため数えない", "not counted while waiting", "待机中不计数");
                else if (Cnt == 0) tot = Lx.T("直近 0 回", "last 0", "最近 0 次");
                else tot = Lx.T("直近 " + Hit + "/" + Cnt + " = " + Conf.ToString("0") + "%", "last " + Hit + "/" + Cnt + " = " + Conf.ToString("0") + "%", "最近 " + Hit + "/" + Cnt + " = " + Conf.ToString("0") + "%")
                    + (Cnt >= nn ? (Conf >= VisionCfg.NgPct ? " ≥ " : " < ") + VisionCfg.NgPct + "% → " + (Conf >= VisionCfg.NgPct ? "OK" : "NG") : Lx.T("（" + nn + " 回たまるまで判定しない）", " (no judgement until " + nn + ")", "（满 " + nn + " 次前不判定）"));
                f.Calc = now + " → " + tot;
            }
            frameStop = !counting ? "WAIT" : meas > 0 ? "" : st == 'U' ? "UNSTABLE" : "SHIELD"; if (Cnt > 0) holdConf = Conf; if (Judge == "OK" || Judge == "NG") holdNg = Judge == "NG" ? 1 : 0;
            Hist.Add(!counting ? '-' : st == 'D' ? (hit < meas ? 'p' : 'o') : st == 'N' ? 'n' : '-'); ConfHist.Add(Conf); while (Hist.Count > HistN) { Hist.RemoveAt(0); ConfHist.RemoveAt(0); }
        }

        // ---- BMP の読取りと表示用画像
        static int LE(byte[] b, int o) { return b[o] | (b[o + 1] << 8) | (b[o + 2] << 16) | (b[o + 3] << 24); }
        /// <summary>BMP（24／32bit 無圧縮）は直接読む。JPEG などそれ以外の形式は GDI+ で展開して 24bit にする。</summary>
        static bool Decode(byte[] bmp, out byte[] px, out int off, out int w, out int h, out int stride, out bool bottomUp, out int bpp)
        {
            px = bmp; off = 0; w = h = stride = 0; bottomUp = false; bpp = 3;
            if (bmp.Length > 54 && bmp[0] == (byte)'B' && bmp[1] == (byte)'M')
            {
                int bits = bmp[28] | (bmp[29] << 8), comp = LE(bmp, 30); w = LE(bmp, 18); h = LE(bmp, 22); off = LE(bmp, 10); bottomUp = h > 0; h = Math.Abs(h);
                if (comp == 0 && (bits == 24 || bits == 32) && w > 0 && h > 0) { bpp = bits / 8; stride = ((w * bits + 31) / 32) * 4; if ((long)off + (long)stride * h <= bmp.Length) return true; }
            }
            using (MemoryStream ms = new MemoryStream(bmp)) using (Bitmap b = new Bitmap(ms))
            {
                w = b.Width; h = b.Height; BitmapData bd = b.LockBits(new Rectangle(0, 0, w, h), ImageLockMode.ReadOnly, PixelFormat.Format24bppRgb);
                try { stride = bd.Stride; px = new byte[stride * h]; Marshal.Copy(bd.Scan0, px, 0, px.Length); } finally { b.UnlockBits(bd); }
                off = 0; bottomUp = false; bpp = 3; return true;
            }
        }
        const int DispW = 370, FullW = 680;
        /// <summary>探索枠の設定画面用: 最後に受け取った画像の全体（幅 680 に縮小）と、そのときの探索枠・見つけたメニスカス・解析範囲（元画像の画素）。Lk の中で読む。</summary>
        public static Bitmap Full; public static Size FullSize; public static Rectangle FullFrame, FullBox, FullWin; public static int FullProc = -1;
        static Bitmap MakeDisp(byte[] px, int off, int w, int h, int stride, bool bottomUp, int bpp, out double scale) { return RenderDisp(px, off, w, h, stride, bottomUp, bpp, DispW, DispCfg, out scale); }
        static Bitmap MakeDisp(byte[] px, int off, int w, int h, int stride, bool bottomUp, int bpp, int dw, out double scale) { return RenderDisp(px, off, w, h, stride, bottomUp, bpp, dw, null, out scale); }
        [ThreadStatic] static VisionProcCfg DispCfg;   // ProcessImage が処理中の工程の設定（表示の調整）
        /// <summary>画像調整（黒レベル・白レベル・ガンマ）の明るさ変換表。</summary>
        public static byte[] AdjLut(VisionProcCfg pc)
        {
            byte[] lut = new byte[256]; double b = pc.DispBlack, wv = Math.Max(b + 1, pc.DispWhite);
            for (int i = 0; i < 256; i++) lut[i] = (byte)Math.Round(255 * Math.Pow(Math.Max(0.0, Math.Min(1.0, (i - b) / (wv - b))), pc.DispGamma));
            return lut;
        }
        /// <summary>表示用の明るさ変換表。pc の画像調整が ON なら変換なし（V2-v24: 調整は Adjust で解析の前に済ませてある）、そうでなければ [Vision] display_gain・display_gamma。</summary>
        public static byte[] DispLut(VisionProcCfg pc)
        {
            byte[] lut = new byte[256];
            if (pc != null && pc.DispAdj) for (int i = 0; i < 256; i++) lut[i] = (byte)i;
            else for (int i = 0; i < 256; i++) lut[i] = (byte)Math.Round(255 * Math.Pow(Math.Min(1.0, i / 255.0 * VisionIni.Gain), VisionIni.Gamma));
            return lut;
        }
        public const long AdjDetailMaxPx = 4000000;   // 凹凸強調を掛ける範囲の上限 [画素]（探索枠なしの原画など、これより大きい範囲には掛けない）
        /// <summary>画像調整（V2-v24）: 凹凸強調 → 黒レベル・白レベル・ガンマを画素列に掛ける。解析と表示の両方がこの結果を使う。上から下・隙間なしの画素列で返す。</summary>
        public static byte[] Adjust(byte[] px, int off, int w, int h, int stride, bool bottomUp, int bpp, VisionProcCfg pc)
        {
            int rs = w * bpp; byte[] o = new byte[rs * h];
            for (int y = 0; y < h; y++) Buffer.BlockCopy(px, off + (bottomUp ? h - 1 - y : y) * stride, o, y * rs, rs);
            if (pc.DispDetail > 0 && (long)w * h <= AdjDetailMaxPx) Detail(o, w, h, rs, bpp, Math.Max(2, w / 60), pc.DispDetail);
            byte[] lut = AdjLut(pc);
            if (bpp == 3) for (int i = 0; i < o.Length; i++) o[i] = lut[o[i]];
            else for (int i = 0; i < o.Length; i += bpp) { o[i] = lut[o[i]]; o[i + 1] = lut[o[i + 1]]; o[i + 2] = lut[o[i + 2]]; }
            return o;
        }
        /// <summary>表示用の縮小画像を作る（V2-v23）。縮小は出力 1 画素あたり最大 2×2 点の平均（元画像の全画素は読まない）。pc=null または表示調整 OFF のときは従来の明るさ補正。</summary>
        public static Bitmap RenderDisp(byte[] px, int off, int w, int h, int stride, bool bottomUp, int bpp, int dw, VisionProcCfg pc, out double scale)
        {
            int dh = Math.Max(1, (int)Math.Round(dw * (double)h / w)); scale = dw / (double)w; byte[] lut = DispLut(pc);
            int ds = ((dw * 3 + 3) / 4) * 4; byte[] o = new byte[ds * dh];
            int[] xa = new int[dw], xb = new int[dw];
            for (int x = 0; x < dw; x++) { int x0 = (int)((long)x * w / dw), x1 = Math.Min(w, Math.Max(x0 + 1, (int)((long)(x + 1) * w / dw))), n = x1 - x0; if (x0 >= w) { x0 = w - 1; n = 1; } xa[x] = (x0 + n / 4) * bpp; xb[x] = (n >= 2 ? x0 + (3 * n) / 4 : x0) * bpp; }
            for (int y = 0; y < dh; y++)
            {
                int y0 = Math.Min(h - 1, (int)((long)y * h / dh)), y1 = Math.Min(h, Math.Max(y0 + 1, (int)((long)(y + 1) * h / dh))), ny = y1 - y0, ya = y0 + ny / 4, yb = ny >= 2 ? y0 + (3 * ny) / 4 : y0;
                int ra = off + (bottomUp ? h - 1 - ya : ya) * stride, rb = off + (bottomUp ? h - 1 - yb : yb) * stride, d = y * ds;
                for (int x = 0; x < dw; x++, d += 3)
                {
                    int a = ra + xa[x], b = ra + xb[x], c = rb + xa[x], e = rb + xb[x];
                    o[d] = (byte)((px[a] + px[b] + px[c] + px[e] + 2) >> 2); o[d + 1] = (byte)((px[a + 1] + px[b + 1] + px[c + 1] + px[e + 1] + 2) >> 2); o[d + 2] = (byte)((px[a + 2] + px[b + 2] + px[c + 2] + px[e + 2] + 2) >> 2);
                }
            }
            for (int y = 0; y < dh; y++) { int d = y * ds; for (int x = 0; x < dw * 3; x++) o[d + x] = lut[o[d + x]]; }
            Bitmap bm = new Bitmap(dw, dh, PixelFormat.Format24bppRgb); BitmapData bd = bm.LockBits(new Rectangle(0, 0, dw, dh), ImageLockMode.WriteOnly, PixelFormat.Format24bppRgb);
            try { for (int y = 0; y < dh; y++) Marshal.Copy(o, y * ds, new IntPtr(bd.Scan0.ToInt64() + (long)y * bd.Stride), dw * 3); } finally { bm.UnlockBits(bd); }
            return bm;
        }
        /// <summary>凹凸強調: 出力 = 元 + k ×（元 − 周囲の平均）。周囲の平均は半径 r の箱形（横→縦の移動平均）。縮小後の画像に掛けるので軽い。</summary>
        static void Detail(byte[] o, int w, int h, int ds, int bpp, int r, double k)
        {
            int[] src = new int[w * h], tmp = new int[w * h]; int kk = (int)Math.Round(k * 256);
            for (int c = 0; c < 3; c++)
            {
                for (int y = 0; y < h; y++) for (int x = 0; x < w; x++) src[y * w + x] = o[y * ds + x * bpp + c];
                for (int y = 0; y < h; y++) { int row = y * w, sum = 0, n = 0; for (int x = 0; x <= Math.Min(r, w - 1); x++) { sum += src[row + x]; n++; } for (int x = 0; x < w; x++) { tmp[row + x] = sum / n; int add = x + r + 1, sub = x - r; if (add < w) { sum += src[row + add]; n++; } if (sub >= 0) { sum -= src[row + sub]; n--; } } }
                for (int x = 0; x < w; x++)
                {
                    int sum = 0, n = 0; for (int y = 0; y <= Math.Min(r, h - 1); y++) { sum += tmp[y * w + x]; n++; }
                    for (int y = 0; y < h; y++) { int v0 = src[y * w + x], v = v0 + (((v0 - sum / n) * kk) >> 8); o[y * ds + x * bpp + c] = (byte)(v < 0 ? 0 : v > 255 ? 255 : v); int add = y + r + 1, sub = y - r; if (add < h) { sum += tmp[add * w + x]; n++; } if (sub >= 0) { sum -= tmp[sub * w + x]; n--; } }
                }
            }
        }
        /// <summary>設定画面が画像の全体（Full）を必要としている数。0 のときは作らない（V2-v23: 負荷低減）。</summary>
        public static int FullWanted;
        /// <summary>最新の画像から Full を今すぐ作る（探索枠の設定画面を開いたとき）。</summary>
        public static void BuildFullNow()
        {
            byte[] raw; lock (Lk) { if (Full != null || Cur == null || Cur.Raw == null) return; raw = Cur.Raw; }
            try { byte[] px; int off, w, h, stride, bpp; bool bu; Decode(raw, out px, out off, out w, out h, out stride, out bu, out bpp); double fs; Bitmap b = RenderDisp(px, off, w, h, stride, bu, bpp, FullW, null, out fs); lock (Lk) { if (Full == null) Full = b; else b.Dispose(); } }
            catch (Exception ex) { M.Log("VisionView: 全体画像の作成に失敗 — " + ex.Message); }
        }
        static int dispBuilding;
        /// <summary>右欄を開いたときなど、最新の画像に表示用画像が無ければ作る（V2-v29。別スレッドで作り、できたら描き直す）。</summary>
        public static void BuildDispAsync()
        {
            VFrame f; lock (Lk) { f = Cur; if (f == null || f.Disp != null || f.Raw == null) return; }
            if (Interlocked.CompareExchange(ref dispBuilding, 1, 0) != 0) return;
            ThreadPool.QueueUserWorkItem(delegate
            {
                try
                {
                    byte[] px; int w, h, bpp, proc; long no; if (!LatestCrop(out px, out w, out h, out bpp, out proc, out no)) return;
                    if (proc >= 0 && VisionCfg.P[proc].DispAdj) px = Adjust(px, 0, w, h, w * bpp, false, bpp, VisionCfg.P[proc]);
                    double dsc; DispCfg = proc >= 0 ? VisionCfg.P[proc] : null; Bitmap b = MakeDisp(px, 0, w, h, w * bpp, false, bpp, out dsc); bool used = false;
                    lock (Lk) { if (Cur == f && f.Disp == null) { f.Disp = b; f.DispScale = dsc; used = true; } }
                    if (used) Notify(); else b.Dispose();
                }
                catch (Exception ex) { M.Log("VisionView: 表示用画像の作成に失敗 — " + ex.Message); }
                finally { Interlocked.Exchange(ref dispBuilding, 0); }
            });
        }
        /// <summary>最新の画像の解析範囲（探索枠で切り出した範囲。鮮鋭化済み）を返す（画像調整画面のプレビュー用）。上から下・隙間なしの画素列。</summary>
        public static bool LatestCrop(out byte[] px, out int w, out int h, out int bpp, out int proc, out long frameNo)
        {
            px = null; w = h = 0; bpp = 3; proc = -1; frameNo = -1; byte[] raw; Rectangle win; bool framed;
            lock (Lk) { if (Cur == null || Cur.Raw == null) return false; raw = Cur.Raw; win = Cur.Win; framed = Cur.Framed; proc = Cur.Proc; frameNo = Frames; }
            try
            {
                int off, stride; bool bu; Decode(raw, out px, out off, out w, out h, out stride, out bu, out bpp); int fw = w;
                if (!framed || win.Width <= 0 || win.Height <= 0 || win.Right > w || win.Bottom > h) win = new Rectangle(0, 0, w, h);
                px = VisionLocate.Crop(px, off, w, h, stride, bu, bpp, win); w = win.Width; h = win.Height;
                if (proc >= 0 && VisionCfg.P[proc].Sharp > 0 && (long)w * h <= 4000000) { double kk = Math.Max(1.0, fw / (double)VisionLocate.RefW); px = VisionLocate.Sharpen(px, 0, w, h, w * bpp, false, bpp, VisionCfg.P[proc].SharpSigma * kk, VisionCfg.P[proc].Sharp); }
                return true;
            }
            catch (Exception ex) { M.Log("VisionView: プレビュー用の画像を作れません — " + ex.Message); px = null; return false; }
        }
        static string ProcFromName(string name)
        {
            string n = Path.GetFileNameWithoutExtension(name).ToUpperInvariant(); int u = n.LastIndexOf('_'); if (u < 0) return null; string s = n.Substring(u + 1); return Array.IndexOf(ProcNames, s) >= 0 ? s : null;
        }
        public static DateTime TimeFromName(string name, DateTime def)
        {
            string n = Path.GetFileName(name); DateTime t;
            if (n.Length >= 14 && DateTime.TryParseExact(n.Substring(0, 14), "yyyyMMddHHmmss", CultureInfo.InvariantCulture, DateTimeStyles.None, out t)) return t;
            if (n.Length >= 13 && DateTime.TryParseExact(n.Substring(0, 13), "yyMMdd_HHmmss", CultureInfo.InvariantCulture, DateTimeStyles.None, out t)) return t;   // XG-X の画像出力のファイル名（例 261127_143305_0000005049_&Cam1Img.jpg）
            return def;
        }

        /// <summary>画像 1 枚を処理する（解析スレッドから呼ぶ。検証モードでは直接呼ぶ）。</summary>
        public static VFrame ProcessImage(byte[] bmp, string name, DateTime time, bool makeDisp)
        {
            VFrame f = new VFrame(); f.Name = name; f.Time = time; f.Raw = bmp; System.Diagnostics.Stopwatch pw = System.Diagnostics.Stopwatch.StartNew(); double pDec = 0, pDisp = 0, pT;
            byte[] px; int off, w, h, stride, bpp; bool bu;
            try { Decode(bmp, out px, out off, out w, out h, out stride, out bu, out bpp); }
            catch (Exception ex) { M.Log("VisionView: 画像を読めません " + name + " — " + ex.Message); return null; }
            pDec = pw.Elapsed.TotalMilliseconds;
            int proc = CurrentProc(ProcFromName(name)); if (proc >= 0 && !VisionIni.ProcOn[proc]) proc = -1;
            f.Proc = proc; f.ProcName = proc >= 0 ? ProcNames[proc] : "";
            // 探索枠（V2-v11）: 枠の中でメニスカスを探し、その周辺だけを切り出して解析・表示する
            Bitmap full = null; int fw = w, fh = h; Rectangle fr = Rectangle.Empty, box = Rectangle.Empty;
            if (proc >= 0 && VisionCfg.P[proc].Roi)
            {
                VisionProcCfg pr = VisionCfg.P[proc]; fr = VisionLocate.FrameRect(pr, w, h); Rectangle win = fr; f.Framed = true;
                try
                {
                    if (pr.RoiAuto) { f.Located = VisionLocate.Find(px, off, w, h, stride, bu, bpp, fr, out box); if (f.Located) win = VisionLocate.Window(box, w, h); }
                    if (makeDisp && FullWanted > 0) { pT = pw.Elapsed.TotalMilliseconds; double fs; full = MakeDisp(px, off, w, h, stride, bu, bpp, FullW, out fs); pDisp += pw.Elapsed.TotalMilliseconds - pT; }
                    px = VisionLocate.Crop(px, off, w, h, stride, bu, bpp, win); off = 0; w = win.Width; h = win.Height; stride = w * bpp; bu = false; f.Win = win;
                }
                catch (Exception ex) { M.Log("VisionView: 探索枠の処理で例外 — " + ex.Message); f.Framed = false; }
            }
            if (proc >= 0 && VisionCfg.P[proc].Sharp > 0 && (long)w * h <= 4000000)   // 鮮鋭化（V2-v13）。大きすぎる範囲（探索枠なしの原画など）には掛けない
            {
                try { double kk = Math.Max(1.0, fw / (double)VisionLocate.RefW); px = VisionLocate.Sharpen(px, off, w, h, stride, bu, bpp, VisionCfg.P[proc].SharpSigma * kk, VisionCfg.P[proc].Sharp); off = 0; stride = w * bpp; bu = false; f.Sharpened = true; }
                catch (Exception ex) { M.Log("VisionView: 鮮鋭化で例外 — " + ex.Message); }
            }
            if (proc >= 0 && VisionCfg.P[proc].DispAdj)   // 画像調整（V2-v24）: 解析の前に掛ける。解析と表示が同じ画像を使う
            {
                try { px = Adjust(px, off, w, h, stride, bu, bpp, VisionCfg.P[proc]); off = 0; stride = w * bpp; bu = false; }
                catch (Exception ex) { M.Log("VisionView: 画像調整で例外 — " + ex.Message); }
            }
            if (proc >= 0 && VisionCfg.P[proc].Contour != 0 && (VisionCfg.P[proc].Band || VisionCfg.P[proc].Contour == 3)) { f.R = AnalyzeBandFrame(px, off, w, h, stride, bu, bpp, proc); LastMs = f.R.Ms; }   // V2-v26: 帯解析（縮小しない）
            else if (proc >= 0) { int ow, oh; double sc; byte[] red = VisionAnalyzer.Red(px, off, w, h, stride, bu, bpp, out ow, out oh, out sc); f.R = VisionAnalyzer.Analyze(red, ow, oh, sc, Param(VisionCfg.P[proc])); LastMs = f.R.Ms; }
            Bitmap disp = null; double dsc = 1; pT = pw.Elapsed.TotalMilliseconds; bool wantDisp = makeDisp && Surface.PaneOpen;   // V2-v29: 右欄を閉じている・最小化・アイコン化の間は表示用画像を作らない
            if (makeDisp) { try { if (wantDisp) { DispCfg = proc >= 0 ? VisionCfg.P[proc] : null; disp = MakeDisp(px, off, w, h, stride, bu, bpp, out dsc); } if (full == null && FullWanted > 0) { double fs; full = MakeDisp(px, off, w, h, stride, bu, bpp, FullW, out fs); } } catch (Exception ex) { M.Log("VisionView: 表示用画像の作成に失敗 — " + ex.Message); } }
            f.DispScale = dsc; pDisp += pw.Elapsed.TotalMilliseconds - pT;
            if (makeDisp) { Perf.Add(2, pw.Elapsed.TotalMilliseconds); Perf.Add(3, pDec); if (f.R != null) Perf.Add(4, f.R.Ms); Perf.Add(5, pDisp); }
            lock (Lk)
            {
                JudgeFrame(f, CameraCfg.PlayMs); f.Disp = disp; VFrame old = Cur; Cur = f; Frames++;
                if (f.Framed && VisionCfg.P[proc].RoiAuto && !f.Located) f.Comment = Lx.T("メニスカスを自動検出できず、探索枠の全体を解析しました　", "Meniscus not auto-detected; the whole search frame was analysed  ", "未能自动检出光圈，已按整个搜索框解析　") + f.Comment;
                if (makeDisp) { if (Full != null) { try { Full.Dispose(); } catch (Exception) { } } Full = full; FullSize = new Size(fw, fh); FullFrame = fr; FullBox = box; FullWin = f.Framed ? f.Win : Rectangle.Empty; FullProc = proc; }
                if (old != null && old.Disp != null) { try { old.Disp.Dispose(); } catch (Exception) { } }
            }
            return f;
        }

        // ---- 解析スレッド（最新の 1 枚だけを持つ。解析が間に合わないときは古い画像を飛ばす）
        class Job { public byte[] Bmp; public string Name; public DateTime Time; }
        static Job pending; static readonly object jobLk = new object(); static readonly AutoResetEvent jobEv = new AutoResetEvent(false); static Thread worker, feeder; static volatile bool stop; static ImageReceiver rx; static ImageStore store; static TcpListener simL; static XgxSpoolWatcher xw; static XgxBridgeHost xh; static bool xgxSim;
        public static void Submit(byte[] bmp, string name, DateTime time) { lock (jobLk) { if (pending != null) Dropped++; Job j = new Job(); j.Bmp = bmp; j.Name = name; j.Time = time; pending = j; } jobEv.Set(); }
        static void Notify() { Control c = Ui; try { if (c != null && c.IsHandleCreated && !c.IsDisposed) c.BeginInvoke(new Action(delegate { FlushEvents(); M.Fire(); })); else FlushEvents(); } catch (Exception) { } }
        static volatile bool working;
        /// <summary>解析スレッドが処理中・休止中、または解析待ちの画像がある（V2-v29）。</summary>
        public static bool Busy { get { return working || pending != null; } }
        public static long SkippedBusy;   // CV シリーズ: 解析中に届いて、保存も解析もしなかった枚数
        public static double BusyMs, RestMs;   // 画像処理に使った時間と、CPU 上限のために休んだ時間の累計 [ms]
        static void Work()
        {
            while (!stop)
            {
                jobEv.WaitOne(500); Job j; lock (jobLk) { j = pending; pending = null; working = j != null; }
                if (j == null || stop) { working = false; continue; }
                try { ThreadPriority want = VisionIni.CpuLowPri ? ThreadPriority.BelowNormal : ThreadPriority.Normal; if (Thread.CurrentThread.Priority != want) Thread.CurrentThread.Priority = want; } catch (Exception) { }
                long bt0 = System.Diagnostics.Stopwatch.GetTimestamp();
                try { VFrame fr = ProcessImage(j.Bmp, j.Name, j.Time, true); VisionSnap.Auto(fr); } catch (Exception ex) { M.Log("VisionView: 画像処理で例外 — " + ex); }
                { double busy = (System.Diagnostics.Stopwatch.GetTimestamp() - bt0) * 1000.0 / System.Diagnostics.Stopwatch.Frequency; int rest = VisionIni.ThrottleMs(busy); BusyMs += busy; if (rest > 0) { RestMs += rest; Sleep(rest); } }   // V2-v25: CPU 使用率の上限を守るための休み
                working = false;
                try { XgxSpoolWatcher w = xw; if (w != null) w.Kick(); } catch (Exception) { }   // V2-v14: 解析が終わったら、すぐ次の画像を取りに行く
                if (Frames % 50 == 1) M.Log("VisionView: 処理 " + Frames + " 枚（解析 " + LastMs.ToString("0") + " ms、コア " + VisionIni.CoresUsed + "、上限 " + (VisionIni.CpuLimit <= 0 || VisionIni.CpuLimit >= 100 ? "なし" : VisionIni.CpuLimit + "%") + "、処理 計 " + (BusyMs / 1000).ToString("0.0") + " 秒・休み 計 " + (RestMs / 1000).ToString("0.0") + " 秒、解析待ちで飛ばした画像 " + Dropped + " 枚、読まずに捨てた画像 " + ((xw != null ? xw.FilesSkippedBusy : 0) + SkippedBusy) + " 枚）判定 " + Judge + (double.IsNaN(Conf) ? "" : " 真偽度 " + Conf.ToString("0") + "%"));
                Notify();
            }
        }
        static string Abs(string p) { return Path.IsPathRooted(p) ? p : Path.Combine(Ini.ExeDir, p); }
        static string[] PlayFiles() { string d = Abs(CameraCfg.PlayFolder); if (!Directory.Exists(d)) return new string[0]; List<string> l = new List<string>(); foreach (string f in Directory.GetFiles(d)) if (Ferrotec.CvImageSaver40.ImgFmt.IsImage(f)) l.Add(f); l.Sort(StringComparer.OrdinalIgnoreCase); return l.ToArray(); }
        static void Sleep(int ms) { DateTime e = DateTime.Now.AddMilliseconds(ms); while (!stop && DateTime.Now < e) Thread.Sleep(Math.Min(50, Math.Max(1, (int)(e - DateTime.Now).TotalMilliseconds))); }
        /// <summary>ファイル再生: 再生フォルダの BMP をファイル名順に一定間隔で解析へ渡す。</summary>
        static void PlayLoop()
        {
            int i = 0; string[] fs = PlayFiles();
            while (!stop)
            {
                if (fs.Length == 0 || i >= fs.Length)
                {
                    if (fs.Length > 0 && !CameraCfg.PlayLoop) { SrcStatus = Lx.T("再生終了", "Playback finished", "回放结束"); Sleep(500); continue; }
                    fs = PlayFiles(); i = 0; if (fs.Length == 0) { SrcStatus = Lx.T("再生フォルダに画像（BMP／JPG）がありません: ", "No image (BMP/JPG) in playback folder: ", "回放文件夹中没有图像（BMP／JPG）: ") + CameraCfg.PlayFolder; Notify(); Sleep(2000); continue; }
                }
                try { byte[] b = System.IO.File.ReadAllBytes(fs[i]); string n = Path.GetFileName(fs[i]); Submit(b, n, TimeFromName(n, DateTime.Now)); SrcStatus = Lx.T("ファイル再生 ", "Playback ", "文件回放 ") + (i + 1) + "/" + fs.Length; }
                catch (Exception ex) { M.Log("VisionView: 再生ファイルを読めません " + fs[i] + " — " + ex.Message); }
                i++; Sleep(CameraCfg.PlayMs);
            }
        }
        /// <summary>模擬カメラ: 再生フォルダの BMP を、画像出力ポートと同じ T1 電文で本機内（127.0.0.1）へ送る。</summary>
        static void SimLoop()
        {
            long n = 0;
            while (!stop)
            {
                try
                {
                    using (TcpClient c = simL.AcceptTcpClient())
                    {
                        NetworkStream st = c.GetStream(); string[] fs = PlayFiles(); int i = 0;
                        while (!stop && fs.Length > 0)
                        {
                            if (i >= fs.Length) { if (!CameraCfg.PlayLoop) { Sleep(500); continue; } i = 0; }
                            byte[] bmp = System.IO.File.ReadAllBytes(fs[i++]); int len = bmp.Length + 1; n++;
                            byte[] hd = Encoding.ASCII.GetBytes("T1," + Math.Max(1, CameraCfg.CameraNo) + ",0," + n.ToString("D10", CultureInfo.InvariantCulture) + "," + len.ToString("D7", CultureInfo.InvariantCulture) + ","), dl = Encoding.ASCII.GetBytes(CameraCfg.Delimiter == 1 ? "\r\n" : "\r");
                            st.Write(hd, 0, hd.Length); st.Write(bmp, 0, bmp.Length); st.WriteByte(Checksum.Calculate(bmp, 0, bmp.Length)); st.Write(dl, 0, dl.Length); Sleep(CameraCfg.PlayMs);
                        }
                        if (fs.Length == 0) Sleep(2000);
                    }
                }
                catch (Exception) { if (!stop) Sleep(500); }
            }
        }
        static CvSettings CamSettings(bool sim)
        {
            CvSettings s = new CvSettings(); s.Ip = sim ? "127.0.0.1" : CameraCfg.Ip[0] + "." + CameraCfg.Ip[1] + "." + CameraCfg.Ip[2] + "." + CameraCfg.Ip[3]; s.Port = CameraCfg.Port; s.CameraNo = CameraCfg.CameraNo; s.ReconnectSec = CameraCfg.ReconnectSec; s.TimeoutSec = CameraCfg.TimeoutSec;
            s.RejectChecksum = CameraCfg.RejectChecksum; s.RawDump = CameraCfg.RawDump; s.Save = CameraCfg.Save; s.Folder = CameraCfg.Folder; s.SaveEvery = CameraCfg.SaveMode == 1 ? Math.Max(1, CameraCfg.SaveEvery) : 1; s.MaxFiles = CameraCfg.MaxFiles; s.KeepDays = CameraCfg.KeepDays; s.CleanupHours = CameraCfg.CleanupHours;
            s.LogFolder = DataLog.Folder; int p = CurrentProc(null); s.Process = p >= 0 ? ProcNames[p] : ""; return s;
        }

        // ---- XG-X（CvImageSaver v1.4.2 の XG-X 取り込みを移植。XgxCore40.cs）
        static string Ip4(int[] a) { return a[0] + "." + a[1] + "." + a[2] + "." + a[3]; }
        /// <summary>XG-X 取り込みの設定（フォルダは絶対パスにして渡す）。sim＝模擬 XG-X（ブリッジを使わず、本機内で受信フォルダへ BMP を書く）。</summary>
        public static XgxSettings XgxSet(bool sim)
        {
            XgxSettings x = new XgxSettings(); x.Mode = sim ? XgxSettings.ModeFolder : CameraCfg.XgxMode; x.Ip = Ip4(CameraCfg.XgxIp); x.SpoolFolder = Abs(CameraCfg.XgxSpool); x.VapiFolder = CameraCfg.XgxVapi.Trim(); x.BridgeExe = CameraCfg.XgxBridgeExe.Trim(); x.BaseDir = Ini.ExeDir;
            x.SampleMs = CameraCfg.XgxSampleMs; x.SamplePause = CameraCfg.XgxSamplePause; x.StableMs = CameraCfg.XgxStableMs; x.ScanMs = CameraCfg.XgxScanMs; x.ReconnectSec = CameraCfg.ReconnectSec; x.Detailed = CameraCfg.XgxDetailed; x.Protected = new string[] { Abs(CameraCfg.Folder), Abs(CameraCfg.PlayFolder) }; return x;
        }
        static void StartXgx(bool sim)
        {
            xgxSim = sim; FileLog lg = new FileLog(null); lg.Sink = delegate (string lv, string m) { M.Log("VisionView XG-X: " + m); };
            ImageStore st = new ImageStore(delegate { return CamSettings(false); }, lg, Ini.ExeDir); store = st;
            xw = new XgxSpoolWatcher(delegate { return XgxSet(sim); }, lg, delegate (byte[] data, DateTime time, string rel, bool backlog)
            {
                // XG-X の出力ファイルには判定値が無い。カメラの選択は XG-X 側（画像出力ユニットの対象画像）で行うため、対象カメラの画像として扱う
                CvSettings s = CamSettings(false); ImageFrame fr = new ImageFrame(); fr.Command = "XG"; fr.CameraNo = s.CameraNo; fr.RawJudgement = "?"; fr.ImageData = data; fr.DeclaredLength = data.Length + 1; fr.ChecksumMatches = true;
                string path = st.Save(fr, time); if (path == null && st.LastWriteFailed) return false;   // 保存先へ書けなかった画像は受信フォルダに残して再試行する
                if (!backlog) Submit(data, path != null ? Path.GetFileName(path) : time.ToString("yyyyMMddHHmmss") + (s.Process == "" ? "" : "_" + s.Process) + Ferrotec.CvImageSaver40.ImgFmt.ExtOf(data), time);   // 起動前から残っていた画像は保存だけ行い、解析しない
                return true;
            });
            if (CameraCfg.SkipBusy) xw.Busy = delegate { return Busy; };
            xw.Start();
            if (sim) { feeder = new Thread(XgxSimLoop); feeder.IsBackground = true; feeder.Name = "VisionSimXgx"; feeder.Start(); }
            else if (CameraCfg.XgxMode == 0) { xh = new XgxBridgeHost(delegate { return XgxSet(false); }, lg); xh.Start(); }
        }
        /// <summary>模擬 XG-X: 再生フォルダの BMP を、XG-X の画像ロギングと同じように受信フォルダへ書き込む（途中まで書いて少し置き、残りを書く）。</summary>
        static void XgxSimLoop()
        {
            int i = 0; long n = 0;
            while (!stop)
            {
                try
                {
                    XgxSettings x = XgxSet(true); string[] fs = PlayFiles();
                    if (x.SpoolError() != null || fs.Length == 0) { Sleep(2000); continue; }
                    if (i >= fs.Length) { if (!CameraCfg.PlayLoop) { Sleep(500); continue; } i = 0; }
                    byte[] bmp = System.IO.File.ReadAllBytes(fs[i++]); string dir = Path.Combine(Path.Combine(x.SpoolFolder, "SIM_XGX"), "Image"); Directory.CreateDirectory(dir);
                    string path = Path.Combine(dir, DateTime.Now.ToString("yyyyMMdd_HHmmss_fff") + "_" + (n++ % 10000).ToString("D4") + Ferrotec.CvImageSaver40.ImgFmt.ExtOf(bmp));
                    using (FileStream f = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.Read)) { int half = bmp.Length / 2; f.Write(bmp, 0, half); f.Flush(); Sleep(Math.Min(200, CameraCfg.PlayMs / 3)); f.Write(bmp, half, bmp.Length - half); }
                    Sleep(CameraCfg.PlayMs);
                }
                catch (Exception ex) { if (!stop) { M.Log("VisionView: 模擬 XG-X の書込みに失敗 — " + ex.Message); Sleep(2000); } }
            }
        }
        /// <summary>受信フォルダの設定の誤り（画面表示用。null＝問題なし）。</summary>
        static string XgxSpoolProblem(XgxSettings x)
        {
            switch (x.SpoolErrorCode())
            {
                case 0: return null;
                case 1: return Lx.T("受信フォルダが未設定です", "Receive folder is not set", "接收文件夹未设定");
                case 2: return Lx.T("受信フォルダにドライブ直下は指定できません", "Receive folder cannot be a drive root", "接收文件夹不能指定为驱动器根目录");
                case 3: return Lx.T("受信フォルダのパスが長すぎます（", "Receive folder path is too long (", "接收文件夹路径过长（") + x.SpoolBytes + Lx.T(" バイト。上限 ", " bytes; limit ", " 字节。上限 ") + XgxSettings.SpoolMaxBytes + Lx.T(" バイト、全角は 2 バイト）", " bytes)", " 字节，全角为 2 字节）");
                case 6: return Lx.T("受信フォルダのパスに、この PC の文字コードで表せない文字があります", "Receive folder path has characters outside this PC's ANSI code page", "接收文件夹路径中含有本机字符编码无法表示的字符");
                case 4: return Lx.T("受信フォルダは画像保存フォルダ・再生フォルダと別の場所にしてください", "Receive folder must be separate from the image and playback folders", "接收文件夹请与图像保存文件夹、回放文件夹分开");
                default: return Lx.T("受信フォルダに EXE のフォルダ（またはその上位）は指定できません", "Receive folder cannot be the EXE folder or its parent", "接收文件夹不能指定为 EXE 文件夹（或其上级）");
            }
        }
        /// <summary>ブリッジが終了した理由（終了コード別。画面表示用）。</summary>
        static string XgxReason(XgxBridgeHost h)
        {
            int c = h.LastExitCode;
            if (c == int.MinValue) return h.StartCount == 0 && !System.IO.File.Exists(XgxSet(false).BridgeExePath) ? Lx.T("XgxBridge が見つかりません", "XgxBridge not found", "找不到 XgxBridge") : Lx.T("接続処理中", "connecting", "正在连接");
            if (c == 4) return Lx.T("Vapi.Net.dll が見つかりません（VisionTerminal のフォルダを確認）", "Vapi.Net.dll not found (check VisionTerminal folder)", "找不到 Vapi.Net.dll（请确认 VisionTerminal 文件夹）");
            if (c == 5) return Lx.T("Vapi.Net.dll を読み込めません（VisionTerminal のフォルダを確認）", "Cannot load Vapi.Net.dll (check VisionTerminal folder)", "无法加载 Vapi.Net.dll（请确认 VisionTerminal 文件夹）");
            if (c == 6) return Lx.T("Vapi.Net.dll の版が想定と異なります", "Unexpected Vapi.Net.dll version", "Vapi.Net.dll 版本与预期不符");
            if (c == 20) return Lx.T("XG-X が見つかりません（IP・LAN・ファイアウォールを確認）", "XG-X not found (check IP / LAN / firewall)", "找不到 XG-X（请确认 IP・LAN・防火墙）");
            if (c >= 21 && c <= 24) return Lx.T("XG-X に接続できません（コード " + c + "）", "Cannot connect to XG-X (code " + c + ")", "无法连接 XG-X（代码 " + c + "）");
            if (c >= 30 && c <= 33) return Lx.T("画像ロギングが停止しました（コード " + c + "）。再接続します", "Image logging stopped (code " + c + "). Reconnecting", "图像记录已停止（代码 " + c + "）。正在重连");
            if (c == 0) return Lx.T("再接続します", "reconnecting", "正在重连");
            return Lx.T("XgxBridge が終了しました（コード " + c + "）。PullerView.log を確認", "XgxBridge exited (code " + c + "). See PullerView.log", "XgxBridge 已退出（代码 " + c + "）。请确认 PullerView.log");
        }
        static string XgxStatus()
        {
            XgxSpoolWatcher w = xw; XgxBridgeHost h = xh; XgxSettings x = XgxSet(xgxSim); string sp = XgxSpoolProblem(x); long taken = w != null ? Interlocked.Read(ref w.FilesTaken) : 0;
            string cnt = Lx.T("　取り込み ", "  taken ", "　读取 ") + taken; { long sk = w != null ? Interlocked.Read(ref w.FilesSkipped) : 0; if (x.SampleMs > 0) cnt += Lx.T("　間引き ", "  skipped ", "　舍弃 ") + sk; }
            if (sp != null) { CamConnected = false; return sp; }
            if (xgxSim) { CamConnected = w != null && w.Watching; return Lx.T("模擬 XG-X", "Simulated XG-X", "模拟 XG-X") + cnt; }
            if (h == null) { CamConnected = w != null && w.Watching; return (CamConnected ? Lx.T("受信フォルダを監視中", "Watching receive folder", "正在监视接收文件夹") : Lx.T("受信フォルダにアクセスできません", "Cannot access receive folder", "无法访问接收文件夹")) + cnt; }
            CamConnected = h.Connected;
            return CamConnected ? Lx.T("XG-X 接続中  ", "XG-X connected  ", "XG-X 已连接  ") + x.Ip + cnt : Lx.T("XG-X 未接続  ", "XG-X not connected  ", "XG-X 未连接  ") + x.Ip + " — " + XgxReason(h);
        }
        /// <summary>XG-X の検査設定・画像出力ユニット（ブリッジからの通知。無ければ空文字）。</summary>
        public static string XgxHeader { get { XgxBridgeHost h = xh; string s = h != null ? h.LastHeader : null; return s ?? ""; } }
        /// <summary>設定の確認（設定画面の「設定確認」）。XG-X へは接続せず、フォルダとファイルだけを調べる。</summary>
        static void XgxCheck(Action done)
        {
            XgxSettings x = XgxSet(false); string sp = XgxSpoolProblem(x);
            if (sp != null) TestMsg = sp;
            else if (x.Mode == XgxSettings.ModeBridge)
            {
                if (!System.IO.File.Exists(x.BridgeExePath)) TestMsg = Lx.T("XgxBridge が見つかりません: ", "XgxBridge not found: ", "找不到 XgxBridge: ") + x.BridgeExePath;
                else if (x.VapiFolder == "") TestMsg = Lx.T("VisionTerminal のフォルダが未設定です", "VisionTerminal folder is not set", "VisionTerminal 文件夹未设定");
                else if (!System.IO.File.Exists(Path.Combine(x.VapiFolder, "Vapi.Net.dll"))) TestMsg = Lx.T("指定のフォルダに Vapi.Net.dll がありません", "Vapi.Net.dll not found in the folder", "指定文件夹中没有 Vapi.Net.dll");
                else if (!System.IO.File.Exists(Path.Combine(x.VapiFolder, "libEGL.dll")) || !System.IO.File.Exists(Path.Combine(x.VapiFolder, "libGLESv2.dll"))) TestMsg = Lx.T("libEGL.dll／libGLESv2.dll がありません（VisionTerminal のフォルダか確認）", "libEGL.dll / libGLESv2.dll missing (is this the VisionTerminal folder?)", "缺少 libEGL.dll／libGLESv2.dll（请确认是否为 VisionTerminal 文件夹）");
                else TestMsg = (xh != null && xh.Connected ? Lx.T("受信中です。", "Receiving. ", "正在接收。") : "") + Lx.T("設定に問題は見つかりません（XG-X への接続は試していません）", "No problem found in the settings (connection to XG-X not tested)", "设定未发现问题（未测试与 XG-X 的连接）");
            }
            else TestMsg = Lx.T("設定に問題は見つかりません", "No problem found in the settings", "设定未发现问题");
            done();
        }
        public static bool Running { get { return worker != null; } }
        public static void Start()
        {
            if (worker != null || !VisionCfg.Enable) { if (!VisionCfg.Enable) { Judge = "OFF"; SrcStatus = ""; } return; }
            stop = false; lock (Lk) { ResetJudge(-2); curProc = -2; Judge = "WAIT"; }
            worker = new Thread(Work); worker.IsBackground = true; worker.Name = "VisionWorker"; worker.Start();
            int src = VisionCfg.Source;
            if (src == 1) { feeder = new Thread(PlayLoop); feeder.IsBackground = true; feeder.Name = "VisionPlayback"; feeder.Start(); }
            else if (CameraCfg.Model == 1) StartXgx(src == 2);
            else
            {
                bool sim = src == 2; FileLog lg = new FileLog(null); lg.Sink = delegate (string lv, string m) { M.Log("VisionView カメラ: " + m); };
                if (sim) { try { simL = new TcpListener(IPAddress.Loopback, CameraCfg.Port); simL.Start(); feeder = new Thread(SimLoop); feeder.IsBackground = true; feeder.Name = "VisionSimCam"; feeder.Start(); } catch (Exception ex) { M.Log("VisionView: 模擬カメラを開始できません（ポート " + CameraCfg.Port + "）— " + ex.Message); } }
                store = new ImageStore(delegate { return CamSettings(sim); }, lg, Ini.ExeDir); rx = new ImageReceiver(delegate { return CamSettings(sim); }, lg, Ini.ExeDir);
                rx.FrameReceived += delegate (ImageFrame fr)
                {
                    CvSettings s = CamSettings(sim); if (s.CameraNo != 0 && fr.CameraNo != s.CameraNo) return; if (!fr.ChecksumMatches && s.RejectChecksum) { store.Save(fr); return; }
                    if (CameraCfg.SkipBusy && Busy) { SkippedBusy++; return; }   // V2-v29: 解析中に届いた画像は保存も解析もしない
                    string path = store.Save(fr); DateTime now = DateTime.Now; string name = path != null ? Path.GetFileName(path) : now.ToString("yyyyMMddHHmmss") + (s.Process == "" ? "" : "_" + s.Process) + ".bmp";
                    Submit(fr.ImageData, name, now);
                };
                rx.Start();
            }
            M.Log("VisionView 開始: source=" + src + " model=" + CameraCfg.Model + " process_source=" + VisionCfg.ProcSource);
        }
        public static void Stop()
        {
            stop = true; jobEv.Set();
            try { if (xh != null) xh.Stop(6000); } catch (Exception) { } xh = null;   // XG-X: ブリッジに画像ロギングの停止・切断を行わせる（応答が無ければ強制終了）
            try { if (xw != null) xw.Stop(); } catch (Exception) { } xw = null;
            try { if (rx != null) rx.Stop(); } catch (Exception) { } rx = null; store = null;
            try { if (simL != null) simL.Stop(); } catch (Exception) { } simL = null;
            try { if (feeder != null) feeder.Join(1500); } catch (Exception) { } feeder = null;
            try { if (worker != null) worker.Join(3000); } catch (Exception) { } worker = null; CamConnected = false;
        }
        public static void Restart() { Stop(); lock (Lk) { if (Cur != null && Cur.Disp != null) { try { Cur.Disp.Dispose(); } catch (Exception) { } } Cur = null; } Start(); }
        /// <summary>入力元の状態（設定画面・画面のコメント用）。</summary>
        public static string Status()
        {
            if (!VisionCfg.Enable) return Lx.T("晶線解析: OFF", "Seam analysis: OFF", "晶线解析: OFF");
            if (VisionCfg.Source == 1) return SrcStatus;
            if (CameraCfg.Model == 1) return XgxStatus();
            ImageReceiver r = rx; CamConnected = r != null && r.Connected; string ep = (VisionCfg.Source == 2 ? "127.0.0.1" : CameraCfg.Ip[0] + "." + CameraCfg.Ip[1] + "." + CameraCfg.Ip[2] + "." + CameraCfg.Ip[3]) + ":" + CameraCfg.Port;
            return (CamConnected ? Lx.T("接続中  ", "Connected  ", "已连接  ") : Lx.T("未接続  ", "Not connected  ", "未连接  ")) + ep + (r != null ? Lx.T("　受信 ", "  received ", "　接收 ") + r.FramesReceived : "");
        }
        /// <summary>接続テスト（設定画面）。別スレッドで接続を試し、終わったら done を呼ぶ。受信中のカメラには接続しない。</summary>
        public static void TestConnect(Action done)
        {
            if (CameraCfg.Model == 1) { XgxCheck(done); return; }
            if (VisionCfg.Source == 0 && rx != null && rx.Connected) { TestMsg = Lx.T("受信中のため接続済みです", "Already connected (receiving)", "正在接收，已连接"); done(); return; }
            string ip = CameraCfg.Ip[0] + "." + CameraCfg.Ip[1] + "." + CameraCfg.Ip[2] + "." + CameraCfg.Ip[3]; int port = CameraCfg.Port, to = CameraCfg.TimeoutSec; TestMsg = Lx.T("接続テスト中…", "Testing…", "连接测试中…");
            ThreadPool.QueueUserWorkItem(delegate
            {
                try
                {
                    using (TcpClient c = new TcpClient())
                    {
                        IAsyncResult ar = c.BeginConnect(ip, port, null, null);
                        if (!ar.AsyncWaitHandle.WaitOne(to * 1000)) { c.Close(); TestMsg = Lx.T("接続できません（タイムアウト " + to + " 秒）", "Cannot connect (timeout " + to + " s)", "无法连接（超时 " + to + " 秒）"); }
                        else { c.EndConnect(ar); TestMsg = Lx.T("接続できました ", "Connected ", "连接成功 ") + ip + ":" + port; }
                    }
                }
                catch (Exception ex) { TestMsg = Lx.T("接続できません: ", "Cannot connect: ", "无法连接: ") + ex.Message; }
                try { done(); } catch (Exception) { }
            });
        }
    }
}
