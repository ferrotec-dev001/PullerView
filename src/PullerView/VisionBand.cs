// VisionView 帯解析（V2-v26）。原画の解像度のまま、リング（メニスカス）の帯だけを読んで晶線の凹凸を求める。
//   1) 粗探索   : 縮小画像でリングのおおよその中心・半径を求める（前回のリングが使えるときは省く＝追従）
//   2) 合わせ込み: 帯の中だけで中心・半径を合わせる
//   3) 最終解析 : 原画の画素を半径方向 0.5 画素刻み・角度 0.5°ごとに 4 本読んで平均し、凹凸を求める（縮小しない）
//   特徴量: edge＝外縁の段差／ridge＝明線の段差／bump＝外縁の凸部の高さ（周囲 ±15°の中央値との差 [%]）
using System;
using System.Collections.Generic;
using System.Diagnostics;

namespace PullerView
{
    /// <summary>前回のリング（追従用）。工程ごとに 1 つ持つ。</summary>
    public class VTrack { public bool Has; public double Cx, Cy, A, Score; public int Quality; public int Since; public void Reset() { Has = false; Since = 0; } }

    /// <summary>固定角の自動除外。直近の画像で毎回ほぼ同じ角度に出る山（＝結晶と一緒に回らない物）を晶線候補から外す。</summary>
    public class VFixed
    {
        public int Frames = 40, MinFrames = 15, Pct = 30; public double Tol = 3;
        readonly Queue<double[]> q = new Queue<double[]>();
        public void Reset() { q.Clear(); }
        public int Count { get { return q.Count; } }
        /// <summary>今回の山の角度を記録し、固定角と判断した山の角度を返す（今回の分も数える）。</summary>
        public List<double> Update(List<double> degs)
        {
            q.Enqueue(degs.ToArray()); while (q.Count > Math.Max(1, Frames)) q.Dequeue();
            List<double> fx = new List<double>(); if (q.Count < MinFrames) return fx;
            foreach (double d in degs) { int n = 0; foreach (double[] f in q) { foreach (double e in f) if (Math.Abs(e - d) <= Tol) { n++; break; } } if (n * 100 >= Pct * q.Count) fx.Add(d); }
            return fx;
        }
    }

    public static partial class VisionAnalyzer
    {
        public static double TCoarse, TRefine, TFine;   // 直近 1 枚の内訳 [ms]（負荷ログ用）
        sealed class Src
        {
            public byte[] P; public int Off, W, H, Stride, Bpp; public bool Bu;
            public bool In(double x, double y) { return x >= 1 && x < W - 2 && y >= 1 && y < H - 2; }
            public double Bil(double x, double y)
            {
                int ix = (int)x, iy = (int)y; double fx = x - ix, fy = y - iy; int r0 = Off + (Bu ? H - 1 - iy : iy) * Stride + ix * Bpp + 2, r1 = Off + (Bu ? H - 2 - iy : iy + 1) * Stride + ix * Bpp + 2;
                return (P[r0] * (1 - fx) + P[r0 + Bpp] * fx) * (1 - fy) + (P[r1] * (1 - fx) + P[r1 + Bpp] * fx) * fy;
            }
        }
        static byte[] Reduce(Src s, int k, out int ow, out int oh)
        {
            ow = s.W / k; oh = s.H / k; byte[] r = new byte[ow * oh]; int n = k * k, hf = n / 2;
            for (int y = 0; y < oh; y++) for (int x = 0; x < ow; x++) { int sum = 0; for (int dy = 0; dy < k; dy++) { int row = s.Off + (s.Bu ? s.H - 1 - (y * k + dy) : y * k + dy) * s.Stride + x * k * s.Bpp + 2; for (int dx = 0; dx < k; dx++) sum += s.P[row + dx * s.Bpp]; } r[y * ow + x] = (byte)((sum + hf) / n); }
            return r;
        }
        /// <summary>粗探索: 1/k の縮小画像でリングのおおよその中心・半径を求める。</summary>
        static bool CoarseLocate(Src s, int k, double q, bool largest, double ex, double ey, double ea, out double cx, out double cy, out double a)
        {
            cx = cy = a = 0; int W, H; byte[] red = Reduce(s, k, out W, out H); if (W < 16 || H < 16) return false; byte[] G = Blur5(red, W, H); int kk = Math.Max(7, (int)(31.0 * s.W / 1216 / k) | 1); byte[] Th = TopHat(G, W, H, kk);
            int mx = 0; for (int i = 0; i < Th.Length; i++) if (Th[i] > mx) mx = Th[i];
            int t = (int)Math.Floor(Math.Max(2.0, mx * 0.35)); bool[] bw = new bool[W * H]; for (int i = 0; i < bw.Length; i++) bw[i] = Th[i] > t;
            if (ea > 0) for (int y = 0; y < H; y++) for (int x = 0; x < W; x++) { double dx = ((x + 0.5) * k - 0.5 - ex) / ea, dy = ((y + 0.5) * k - 0.5 - ey) / (ea * q); if (dx * dx + dy * dy < 1) bw[y * W + x] = false; }   // 内側の輪（結晶頭部の模様など）を除いて、その外側の輪を探す
            int[] lab = new int[W * H]; List<int> area = Label(bw, W, H, lab); if (area.Count < 2) return false;
            if (ea > 0) { for (int i = 0; i < area.Count; i++) area[i] = 0; for (int i = 0; i < lab.Length; i++) if (lab[i] > 0 && bw[i]) area[lab[i]]++; }
            int am = 0; for (int i = 1; i < area.Count; i++) if (area[i] > am) am = area[i]; if (am < 4) return false;
            List<double> xs = new List<double>(), ys = new List<double>();
            for (int i = 0; i < lab.Length; i++) if (lab[i] > 0 && area[lab[i]] >= (largest ? 1.0 : 0.2) * am) { xs.Add(i % W); ys.Add(i / W); }
            if (xs.Count < 8) return false;
            if (!Fit(xs, ys, q, out cx, out cy, out a)) return false; cx = (cx + 0.5) * k - 0.5; cy = (cy + 0.5) * k - 0.5; a *= k; return a >= 3;
        }
        static double[] Gk(double sig) { int h = Math.Max(1, (int)Math.Ceiling(3 * sig)); double[] k = new double[2 * h + 1]; double sm = 0; for (int i = -h; i <= h; i++) { k[i + h] = Math.Exp(-0.5 * i * i / (sig * sig)); sm += k[i + h]; } for (int i = 0; i < k.Length; i++) k[i] /= sm; return k; }
        /// <summary>角度ごとに半径方向の明るさを原画から読む（sub 本の射線を平均）。戻り値 false＝画像の外にかかった。</summary>
        static bool Ray(Src s, double cx, double cy, double a, double b, double deg, double dstep, int sub, double[] R, double[] col)
        {
            int nr = R.Length; bool al = true; for (int i = 0; i < nr; i++) col[i] = 0;
            for (int u = 0; u < sub; u++)
            {
                double d = (deg + ((u + 0.5) / sub - 0.5) * dstep) * Math.PI / 180, cs = Math.Cos(d) * a, sn = Math.Sin(d) * b;
                for (int i = 0; i < nr; i++) { double x = cx + cs * R[i], y = cy + sn * R[i]; if (s.In(x, y)) col[i] += s.Bil(x, y); else al = false; }
            }
            if (sub > 1) for (int i = 0; i < nr; i++) col[i] /= sub;
            return al;
        }
        static int SubRays(double a, double dstep, int want) { double arc = a * dstep * Math.PI / 180; if (arc < 1.5) return 1; if (arc / want < 0.75) return Math.Max(1, (int)(arc / 0.75)); return want; }
        static double[] Radii(double a, double band, double stepPx, int nmin, int nmax, out double st) { int nr = (int)Math.Ceiling(2 * band * a / stepPx) | 1; if (nr < nmin) nr = nmin; if (nr > nmax) nr = nmax; st = 2 * band * a / (nr - 1); double[] R = new double[nr]; for (int i = 0; i < nr; i++) R[i] = (1 - band) + 2 * band * i / (nr - 1); return R; }
        /// <summary>明線（リング）の相対半径: 半径方向 1 次元のトップハット → 重心。fine=false は合わせ込み用（2°刻み・粗い）。</summary>
        static void RidgeCols(Src s, double cx, double cy, double a, double b, double band, bool fine, out double[] ang, out double[] rr, out bool[] ok)
        {
            double dstep = fine ? STEP : 2.0; int na = fine ? 601 : 151; double st; double[] R = fine ? Radii(a, band, 0.5, 41, 601, out st) : Radii(a, band, Math.Max(1.0, 2 * band * a / 80), 9, 161, out st); int nr = R.Length, sub = fine ? SubRays(a, dstep, 4) : 1;
            ang = new double[na]; rr = new double[na]; ok = new bool[na]; double[] pk = new double[na]; bool[] all = new bool[na];
            double[] g = Gk(Math.Max(0.8, (fine ? Math.Min(1.5, 0.015 * a) : Math.Min(2.0, 0.02 * a)) / st)); int gh = g.Length / 2; int hw = Math.Max(2, (int)Math.Round(Math.Max(Math.Min(15.0, 0.25 * a), fine ? 0 : 0.035 * a) / st)); double[] raw = new double[nr], col = new double[nr], mn = new double[nr], op = new double[nr];
            for (int j = 0; j < na; j++)
            {
                ang[j] = -60 + j * dstep; all[j] = Ray(s, cx, cy, a, b, ang[j], dstep, sub, R, raw);
                for (int i = 0; i < nr; i++) { double v = 0; for (int t = -gh; t <= gh; t++) v += g[t + gh] * raw[Refl(i + t, nr)]; col[i] = v; }
                for (int i = 0; i < nr; i++) { double m = double.MaxValue; for (int t = Math.Max(0, i - hw); t <= Math.Min(nr - 1, i + hw); t++) if (col[t] < m) m = col[t]; mn[i] = m; }
                for (int i = 0; i < nr; i++) { double m = double.MinValue; for (int t = Math.Max(0, i - hw); t <= Math.Min(nr - 1, i + hw); t++) if (mn[t] > m) m = mn[t]; op[i] = m; }
                double mxv = 0; for (int i = 0; i < nr; i++) { col[i] -= op[i]; if (col[i] > mxv) mxv = col[i]; }
                double sw = 0, sr = 0; for (int i = 0; i < nr; i++) { double w = col[i] - 0.5 * mxv; if (w > 0) { sw += w; sr += w * R[i]; } }
                pk[j] = mxv; rr[j] = sr / Math.Max(sw, 1e-6);
            }
            double lim = Math.Max(1.5, 0.3 * Percentile(pk, 90)); for (int j = 0; j < na; j++) ok[j] = pk[j] >= lim && all[j];
        }
        /// <summary>リング外縁（外向きに明るさが最も急に落ちる位置）の相対半径。fine=false は合わせ込み用（2°刻み・1 画素刻み）。</summary>
        static void EdgeCols(Src s, double cx, double cy, double a, double b, double band, bool fine, out double[] ang, out double[] rr, out bool[] ok)
        {
            double dstep = fine ? STEP : 2.0; int na = fine ? 601 : 151; double st; double[] R = Radii(a, band, fine ? 0.5 : 1.0, 41, fine ? 801 : 401, out st); int nr = R.Length, sub = fine ? SubRays(a, dstep, 4) : 1;
            ang = new double[na]; rr = new double[na]; ok = new bool[na]; double[] sg = new double[na]; int[] im = new int[na]; bool[] all = new bool[na];
            double sig = Math.Min(1.5, Math.Max(0.75, 0.015 * a)); double[] g = Gk(Math.Max(1.0, sig / st)); int gh = g.Length / 2, mg = Math.Max(2, nr / 30), cw = Math.Max(4, (int)Math.Round(2.0 * sig / st)); double[] raw = new double[nr], col = new double[nr], neg = new double[nr];
            for (int j = 0; j < na; j++)
            {
                ang[j] = -60 + j * dstep; all[j] = Ray(s, cx, cy, a, b, ang[j], dstep, sub, R, raw);
                for (int i = 0; i < nr; i++) { double v = 0; for (int t = -gh; t <= gh; t++) v += g[t + gh] * raw[Refl(i + t, nr)]; col[i] = v; }
                int bi = 0; double bv = 0;
                for (int i = 0; i < nr; i++) { double gr = (i == 0 || i == nr - 1) ? 0 : (col[i + 1] - col[i - 1]) * 0.5 / st; double v = -gr > 0 ? -gr : 0; neg[i] = v; if (v > bv) { bv = v; bi = i; } }
                double sw = 0, sr = 0; for (int i = Math.Max(0, bi - cw); i <= Math.Min(nr - 1, bi + cw); i++) { sw += neg[i]; sr += neg[i] * R[i]; }
                sg[j] = bv; im[j] = bi; rr[j] = sr / Math.Max(sw, 1e-6);
            }
            double lim = 0.3 * Percentile(sg, 90); for (int j = 0; j < na; j++) ok[j] = all[j] && sg[j] >= lim && im[j] > mg && im[j] < nr - 1 - mg;
        }
        /// <summary>合わせ込み: 帯の中だけで中心・半径を合わせる。useEdge＝外縁で合わせる（凸部を外すため、半径の小さい側 60% だけを使う）。</summary>
        static bool RefineRing(Src s, double q, ref double cx, ref double cy, ref double a, double band0, bool useEdge)
        {
            int good = 0; double x0 = cx, y0 = cy, a0 = a;
            for (int it = 0; it < (useEdge ? 3 : 4); it++)
            {
                double[] ang, rr; bool[] ok; double band = useEdge ? band0 : (it == 0 ? band0 : (it == 1 ? Math.Max(0.5 * band0, 0.08) : 0.06));
                if (useEdge) EdgeCols(s, cx, cy, a, a * q, band, false, out ang, out rr, out ok); else RidgeCols(s, cx, cy, a, a * q, band, false, out ang, out rr, out ok);
                List<double> r = new List<double>(); List<int> ix = new List<int>(); for (int j = 0; j < ang.Length; j++) if (ok[j]) { r.Add(rr[j]); ix.Add(j); }
                good = r.Count; if (r.Count < 12) return false;
                List<double> xs = new List<double>(), ys = new List<double>();
                if (useEdge) { double p60 = Percentile(r.ToArray(), 70), p15 = Percentile(r.ToArray(), 15); for (int k = 0; k < r.Count; k++) if (r[k] <= p60 && r[k] >= p15) { double d = ang[ix[k]] * Math.PI / 180; xs.Add(cx + Math.Cos(d) * a * r[k]); ys.Add(cy + Math.Sin(d) * a * q * r[k]); } }
                else { double med = Median(r); List<double> ad = new List<double>(); foreach (double v in r) ad.Add(Math.Abs(v - med)); double lim = 3.5 * 1.4826 * Median(ad) + 0.002; for (int k = 0; k < r.Count; k++) if (Math.Abs(r[k] - med) < lim) { double d = ang[ix[k]] * Math.PI / 180; xs.Add(cx + Math.Cos(d) * a * r[k]); ys.Add(cy + Math.Sin(d) * a * q * r[k]); } }
                double nx, ny, na2; if (!Fit(xs, ys, q, out nx, out ny, out na2)) return false;
                if (na2 < 0.6 * a0 || na2 > 1.6 * a0 || Math.Abs(nx - x0) > 0.6 * a0 || Math.Abs(ny - y0) > 0.6 * a0) return false;   // 元の位置から大きく外れたら採用しない
                cx = nx; cy = ny; a = na2;
            }
            return good >= 12;
        }
        static bool InRanges(double[][] rg, double d) { if (rg == null) return false; foreach (double[] r in rg) if (d >= r[0] && d <= r[1]) return true; return false; }
        /// <summary>凸部の高さ H(θ)[%] = 外縁の相対半径 ÷ 周囲 ±15°の中央値 − 1。</summary>
        static double[] BumpFeat(double[] rr, bool[] ok)
        {
            int n = rr.Length, w = (int)(30.0 / STEP); double[] H = new double[n]; List<double> v = new List<double>(2 * w + 1);
            for (int j = 0; j < n; j++)
            {
                H[j] = double.NaN; if (!ok[j]) continue; v.Clear(); for (int k = Math.Max(0, j - w); k <= Math.Min(n - 1, j + w); k++) if (ok[k]) v.Add(rr[k]);
                if (v.Count < w) continue; double m = Median(v); if (m > 1e-6) H[j] = (rr[j] / m - 1) * 100;
            }
            return H;
        }
        /// <summary>山の選択と判定（edge／ridge／bump 共通）。</summary>
        static VResult Peaks(VParam c, double[] ang, double[] rr, bool[] ok, double cx, double cy, double a, double b)
        {
            VResult R = new VResult(); R.Method = c.Contour; int n = ang.Length; bool edge = c.Contour == 1, bump = c.Contour == 3;
            List<double> v0 = new List<double>(); for (int j = 0; j < n; j++) if (ok[j]) v0.Add(rr[j]);
            if (v0.Count > 0) { double med = Median(v0); for (int j = 0; j < n; j++) rr[j] /= med; }
            int qual = 0; for (int j = 0; j < n; j++) if (ok[j] && rr[j] > 0.94 && rr[j] < 1.06) qual++; R.Quality = qual;
            if (bump) { for (int j = 0; j < n; j++) ok[j] = ok[j] && rr[j] > 0.88 && rr[j] < 1.13; }
            else for (int j = 0; j < n; j++) ok[j] = ok[j] && rr[j] > (edge ? 0.985 : 0.97) && rr[j] < 1.06;
            double[] D;
            if (bump)
            {
                D = BumpFeat(rr, ok); bool ch = false; for (int j = 0; j < n; j++) if (!double.IsNaN(D[j]) && Math.Abs(D[j]) > BumpMax) { ok[j] = false; ch = true; }   // 外縁が大きく外れた点（シールドの切り欠きなど）は無効
                if (ch) D = BumpFeat(rr, ok); if (c.Dip) for (int j = 0; j < n; j++) if (!double.IsNaN(D[j])) D[j] = Math.Abs(D[j]);
            }
            else D = DFeat(rr, ok);
            double[] F = (double[])D.Clone();
            for (int j = 0; j < n; j++) if (!InRanges(c.Ranges, ang[j])) D[j] = double.NaN;
            { List<double> nz = new List<double>(); for (int j = 0; j < n; j++) if (!double.IsNaN(D[j])) nz.Add(Math.Abs(D[j])); R.Noise = nz.Count > 0 ? Median(nz) : double.NaN; }
            double thr = Math.Max(c.Thr, c.Snr > 0 && !double.IsNaN(R.Noise) ? c.Snr * R.Noise : 0);
            int[] ord = new int[n]; double[] key = new double[n]; for (int j = 0; j < n; j++) { ord[j] = j; key[j] = double.IsNaN(D[j]) ? 9e9 : -D[j]; }
            Array.Sort(key, ord);
            foreach (int j in ord)
            {
                if (double.IsNaN(D[j]) || D[j] < thr) break;
                bool far = true; foreach (VSeam s in R.Seams) if (Math.Abs(ang[j] - s.Deg) <= (bump ? 15.0 : 8.0)) far = false; if (!far) continue;
                { int nv = 0; bool higherOut = false; for (int i = j - 6; i <= j + 6; i++) { if (i < 0 || i >= n || double.IsNaN(F[i])) continue; nv++; if (double.IsNaN(D[i]) && F[i] > D[j]) higherOut = true; } if (higherOut || nv < EdgeNv) continue; }   // 検出範囲や有効範囲の端に張り付いた山は採らない
                if (InRanges(c.Exclude, ang[j])) { R.Removed++; continue; }
                int k0 = Math.Max(0, j - 6), k1 = Math.Min(n - 1, j + 6), k = j; double best = double.NegativeInfinity;
                if (edge) { for (int i = k0; i <= k1; i++) if (ok[i] && rr[i] > best) { best = rr[i]; k = i; } }
                else if (!bump) { List<double> v = new List<double>(); for (int i = Math.Max(0, j - 16); i <= Math.Min(n - 1, j + 16); i++) if (ok[i]) v.Add(rr[i]); double bs = v.Count > 0 ? Median(v) : rr[j]; best = -1; for (int i = k0; i <= k1; i++) { double dv = ok[i] ? Math.Abs(rr[i] - bs) : -1.0; if (dv > best) { best = dv; k = i; } } }
                VSeam sm = new VSeam(); sm.Deg = ang[j]; sm.Mark = ang[k]; sm.R = rr[k]; sm.D = D[j]; double dd = sm.Mark * Math.PI / 180; sm.X = cx + Math.Cos(dd) * a * sm.R; sm.Y = cy + Math.Sin(dd) * b * sm.R; R.Seams.Add(sm);
            }
            if (bump && !c.Dip) for (int j = 0; j < n; j++) if (!double.IsNaN(D[j]) && D[j] < 0) D[j] = 0;   // グラフは凸側だけ
            R.Valid = true; R.Cx = cx; R.Cy = cy; R.A = a; R.B = b; R.Ang = ang; R.D = D; Rejudge(R, c); return R;
        }
        /// <summary>山の一覧から判定をやり直す（固定角を外したあとにも使う）。</summary>
        public static void Rejudge(VResult R, VParam c)
        {
            R.Seams.Sort(delegate (VSeam x, VSeam y) { return x.Deg.CompareTo(y.Deg); }); R.P1 = R.P2 = null;
            double ts = c.ThrStrong > 0 ? c.ThrStrong : c.Thr, bestSum = -1;
            for (int i = 0; i < R.Seams.Count; i++) for (int u = i + 1; u < R.Seams.Count; u++)
            { VSeam s = R.Seams[i], w = R.Seams[u]; if (Math.Abs(w.Deg - s.Deg - c.Expect) <= c.PairTol && Math.Max(s.D, w.D) >= ts && s.D + w.D > bestSum) { bestSum = s.D + w.D; if (c.Pair) { R.P1 = s; R.P2 = w; } } }
            R.Detected = c.Pair ? bestSum >= 0 : R.Seams.Count > 0;
        }
        /// <summary>リングの明るさ（角度ごとの帯内の最大値の上位 20% 点）。メニスカスは画像の中で最も明るい輪なので、候補どうしの比較に使う。</summary>
        static double RingScore(Src s, double cx, double cy, double a, double b)
        {
            double st; double[] R = Radii(a, 0.04, 1.0, 5, 41, out st), col = new double[R.Length], pk = new double[151];
            for (int j = 0; j < 151; j++) { bool al = Ray(s, cx, cy, a, b, -60 + j * 2.0, 2.0, 1, R, col); double m = 0; if (al) for (int i = 0; i < col.Length; i++) if (col[i] > m) m = col[i]; pk[j] = m; }
            return Percentile(pk, 80);
        }
        /// <summary>リング候補の優劣。外側の大きい輪を優先し、それ以外は明るい方（同程度なら外側）。</summary>
        static bool Better(VResult n, VResult o)
        {
            if (n.A > 1.3 * o.A && n.Quality >= GoodQuality && n.Score >= OuterScore * o.Score) return true;
            if (o.A > 1.3 * n.A && o.Quality >= GoodQuality && o.Score >= OuterScore * n.Score) return false;
            if (n.A < 0.77 * o.A && o.Quality >= GoodQuality) return false;   // 確かな輪から内側の輪へは移らない
            return n.Score > 1.1 * o.Score || (n.A > 1.05 * o.A && n.Score >= 0.8 * o.Score);
        }
        public static double BumpMax = 6; public static int EdgeNv = 11;
        static VResult BandFrom(Src s, VParam c, double cx, double cy, double a, double band0)
        {
            double q = c.Aspect; if (a < 3) return null;
            if (!RefineRing(s, q, ref cx, ref cy, ref a, band0, false)) { if (c.Contour != 3) return null; }
            if (c.Contour == 3 && !RefineRing(s, q, ref cx, ref cy, ref a, 0.15, true)) return null;
            double[] ang, rr; bool[] ok;
            if (c.Contour == 1) EdgeCols(s, cx, cy, a, a * q, 0.06, true, out ang, out rr, out ok);
            else if (c.Contour == 3) EdgeCols(s, cx, cy, a, a * q, 0.15, true, out ang, out rr, out ok);
            else RidgeCols(s, cx, cy, a, a * q, 0.06, true, out ang, out rr, out ok);
            VResult R = Peaks(c, ang, rr, ok, cx, cy, a, a * q); R.Score = RingScore(s, cx, cy, a, a * q); return R;
        }
        public static int RelocateEvery = 10;   // 追従中でも、この枚数ごとに粗探索の結果と比べる（誤ったリングへの張り付き防止）。1＝毎回
        const int MinQuality = 60, GoodQuality = 300; public static double OuterScore = 0.3;   // Quality＝リングに沿って有効だった角度の数（最大 601）。低いときは早めに粗探索からやり直す
        /// <summary>帯解析の入口。bgr は原画（24/32bit）。tr に前回のリングがあれば追従し、無い・外したときは粗探索からやり直す。</summary>
        public static VResult AnalyzeBand(byte[] bgr, int off, int w, int h, int stride, bool bu, int bpp, VParam c, VTrack tr)
        {
            Src s = new Src(); s.P = bgr; s.Off = off; s.W = w; s.H = h; s.Stride = stride; s.Bu = bu; s.Bpp = bpp; Stopwatch sw = Stopwatch.StartNew(); VResult R = null; TCoarse = TRefine = TFine = 0;
            try
            {
                bool force = tr != null && tr.Has && (++tr.Since >= RelocateEvery || tr.Quality < GoodQuality);   // 確からしさが低い間は毎回探し直す   // ときどき粗探索からやり直して、誤ったリングへの張り付きを防ぐ
                if (tr != null && tr.Has)
                {
                    R = BandFrom(s, c, tr.Cx, tr.Cy, tr.A, 0.12);
                    if (R != null && (R.Quality < MinQuality || R.Quality < 0.5 * tr.Quality || R.Score < 0.7 * tr.Score || R.A < 0.75 * tr.A || R.A > 1.33 * tr.A)) R = null;
                    if (R != null) R.Tracked = true; TRefine = sw.Elapsed.TotalMilliseconds;
                }
                if (R == null || force)
                {
                    int k = Math.Max(2, (int)Math.Round(w / 320.0)); VResult best = null;
                    for (int tries = 0; tries < 2 && k >= 2; tries++, k /= 2)
                    {
                        double t0 = sw.Elapsed.TotalMilliseconds, cx, cy, a; List<VResult> cand = new List<VResult>();
                        for (int md = 0; md < 1; md++)
                        {   // 候補: 明るい部分すべてに当てはめた輪と、その外側の輪
                            t0 = sw.Elapsed.TotalMilliseconds; bool okc = CoarseLocate(s, k, c.Aspect, md == 1, 0, 0, 0, out cx, out cy, out a); TCoarse += sw.Elapsed.TotalMilliseconds - t0;
                            VResult r2 = okc ? BandFrom(s, c, cx, cy, a, 0.15) : null; if (r2 == null || r2.Quality < MinQuality) continue; cand.Add(r2);
                            t0 = sw.Elapsed.TotalMilliseconds; bool oko = CoarseLocate(s, k, c.Aspect, false, r2.Cx, r2.Cy, r2.A * 1.25, out cx, out cy, out a); TCoarse += sw.Elapsed.TotalMilliseconds - t0;
                            VResult r3 = oko && a > 1.3 * r2.A ? BandFrom(s, c, cx, cy, a, 0.15) : null; if (r3 != null && r3.Quality >= MinQuality) cand.Add(r3);
                        }
                        foreach (VResult r2 in cand) if (best == null || Better(r2, best)) best = r2;
                        if (best != null && best.Quality >= GoodQuality) break;   // 確からしさが低いときは、縮小率を半分にしてもう一度探す（小さいリング用）
                    }
                    if (best != null && (R == null || Better(best, R))) R = best;   // 明るい方の輪を採る。同程度の明るさなら外側の輪（メニスカスは最も外側の明るい輪。内側の模様への張り付きを防ぐ）、それ以外は追従の結果を保つ
                    if (tr != null) tr.Since = 0;
                }
            }
            catch (Exception ex) { R = null; M.Log("VisionView 帯解析で例外: " + ex.Message); }
            if (R == null) { R = new VResult(); R.Method = c.Contour; if (tr != null) tr.Reset(); }
            else if (tr != null) { tr.Has = true; tr.Cx = R.Cx; tr.Cy = R.Cy; tr.A = R.A; tr.Quality = R.Quality; tr.Score = R.Score; }
            R.W = w; R.H = h; R.Scale = 1; sw.Stop(); R.Ms = sw.Elapsed.TotalMilliseconds; return R;
        }
    }
}
