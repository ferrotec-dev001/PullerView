// DefaultFiles.cs — 設定ファイルの既定値（V2-v17）
// config\*.ini を EXE に埋め込み、EXE と同じフォルダに設定ファイルが無いときだけ書き出す。
// これにより「設定ファイルが無い状態で起動したときの既定値」と「config\*.ini の内容」が必ず一致する。既にあるファイルは上書きしない。
using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;

namespace PullerView
{
    public static class DefaultFiles
    {
        static readonly string[] Names = { "PullerView.ini", "DataSetting.ini", "VisionView.ini", "McMeta.ini", "ZrMap.ini" };
        /// <summary>今回の起動で書き出したファイル名／書き出せなかった理由（動作ログ用）。</summary>
        public static readonly List<string> Notes = new List<string>();

        /// <summary>無い設定ファイルを既定値で作る。設定の読込みより前に 1 回だけ呼ぶ。</summary>
        public static void EnsureAll()
        {
            Assembly asm = Assembly.GetExecutingAssembly();
            foreach (string n in Names)
            {
                try
                {
                    string path = Ini.InExeDir(n); if (File.Exists(path)) continue;
                    using (Stream st = asm.GetManifestResourceStream("PullerView.Defaults." + n))
                    {
                        if (st == null) { Notes.Add(n + " の既定値が EXE に埋め込まれていません"); continue; }
                        byte[] b = new byte[st.Length]; int off = 0; while (off < b.Length) { int r = st.Read(b, off, b.Length - off); if (r <= 0) break; off += r; }
                        File.WriteAllBytes(path, b); Notes.Add(n + " が無いため既定値で作成しました");
                    }
                }
                catch (Exception ex) { Notes.Add(n + " を既定値で作成できません: " + ex.Message); }
            }
        }
    }
}
