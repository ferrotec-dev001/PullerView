// Perf.cs — 負荷の記録（V2-v20）
// 描画と画像処理に掛かった時間、プロセスの CPU 使用率を集計し、1 分ごとに PullerView.log へ 1 行書く（CPU 負荷の原因を実機で切り分けるため）。
using System;
using System.Diagnostics;

namespace PullerView
{
    public static class Perf
    {
        /// <summary>0=描画（全体） 1=描画（コメントのスクロールのみ） 2=画像 1 枚の処理（全体） 3=うち読み込み（デコード） 4=うち解析 5=うち表示用画像</summary>
        static readonly string[] Names = { "描画(全体)", "描画(コメントのみ)", "画像処理", "うち読込", "うち解析", "うち表示用", "描画(全体)のうち絵の作成" };
        static readonly int[] cnt = new int[7]; static readonly double[] sum = new double[7], max = new double[7]; static readonly object lk = new object();
        static DateTime at = DateTime.MinValue; static TimeSpan cpu0; public static int PeriodSec = EnvSec(); public static string Last = "";
        static int EnvSec() { int v; return int.TryParse(Environment.GetEnvironmentVariable("PV_PERF_SEC"), out v) && v > 0 ? v : 60; }   // 試験用に周期を短くできる
        public static void Add(int kind, double ms) { lock (lk) { cnt[kind]++; sum[kind] += ms; if (ms > max[kind]) max[kind] = ms; }  Tick(); }
        /// <summary>Add のたびに呼ばれる。PeriodSec ごとに集計を PullerView.log へ書いて消す。</summary>
        public static void Tick()
        {
            try
            {
                DateTime now = DateTime.Now; if (at != DateTime.MinValue && now >= at && (now - at).TotalSeconds < PeriodSec) return;
                TimeSpan cpu; lock (lk)
                {
                    if (at != DateTime.MinValue && now >= at && (now - at).TotalSeconds < PeriodSec) return;
                    using (Process pr = Process.GetCurrentProcess()) cpu = pr.TotalProcessorTime;
                    if (at == DateTime.MinValue || now < at) { at = now; cpu0 = cpu; return; }
                }
                double sec = (now - at).TotalSeconds;
                System.Text.StringBuilder sb = new System.Text.StringBuilder();
                double core = (cpu - cpu0).TotalMilliseconds / (sec * 1000) * 100;
                sb.Append("負荷: CPU ").Append(core.ToString("0")).Append("%（1 コア換算。全体では ").Append((core / Environment.ProcessorCount).ToString("0")).Append("%、").Append(Environment.ProcessorCount).Append(" コア）");
                lock (lk)
                {
                    for (int i = 0; i < 7; i++)
                    {
                        if (cnt[i] > 0) sb.Append("　").Append(Names[i]).Append(' ').Append(cnt[i]).Append(" 回 平均 ").Append((sum[i] / cnt[i]).ToString("0.0")).Append(" ms 最大 ").Append(max[i].ToString("0")).Append(" ms");
                        cnt[i] = 0; sum[i] = 0; max[i] = 0;
                    }
                }
                at = now; cpu0 = cpu; Last = sb.ToString(); M.Log(Last);
            }
            catch (Exception) { }
        }
    }
}
