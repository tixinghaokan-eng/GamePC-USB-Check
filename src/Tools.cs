using System;
using System.IO;
using System.IO.Compression;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Security.Cryptography;

namespace GamePC {
    internal static class Tools {
        const string ZipHash="89d108360a3bf2924d3bea837239edaccc22fd6ff5befd3787c4348a9fe4f09d";
        static readonly string[] Names={"adb.exe","AdbWinApi.dll","AdbWinUsbApi.dll","NOTICE.txt"};
        static readonly string[] Digests={
            "bae5ce98846b19caa74a34900850caa8b21d01976932b2ad83baeb5de5651aee",
            "ed20abfb8b423029a2278d3947c1a1235774afd1b0e0e08405591e6f1d237a49",
            "ac658211ac7991ce581f4f2efff86358abdca8eb1bc0f38d7686cbf4215f7c1f"};
        [DllImport("shell32.dll")]
        static extern int SHGetKnownFolderPath(ref Guid key,uint flags,IntPtr token,out IntPtr value);
        internal static string Downloads() {
            if (Environment.OSVersion.Platform==PlatformID.Win32NT) {
                var k=new Guid("374DE290-123F-4565-9164-39C4925E467B");
                IntPtr p;
                if (SHGetKnownFolderPath(ref k,0,IntPtr.Zero,out p)==0) {
                    try { return Marshal.PtrToStringUni(p); } finally { Marshal.FreeCoTaskMem(p); }
                }
            }
            return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),"Downloads");
        }
        static string Digest(Stream data) {
            using (var h=SHA256.Create()) return BitConverter.ToString(h.ComputeHash(data)).Replace("-","").ToLowerInvariant();
        }
        internal static bool Valid(string dir) {
            for(int i=0;i<Digests.Length;i++) {
                string path=Path.Combine(dir,Names[i]);
                if (!File.Exists(path) || new FileInfo(path).Length>12000000) return false;
                using(var file=File.OpenRead(path)) if (Digest(file)!=Digests[i]) return false;
            }
            return true;
        }
        // Read only a pinned archive. The source archive is never changed or deleted.
        internal static string Unpack(string file,string target) {
            using(var s=File.OpenRead(file)) {
                if (s.Length!=8188601 || Digest(s)!=ZipHash)
                    throw new Hint("这个 ZIP 与已核对的 Google 37.0.3 不同。请核实官方来源和版本。新版可解压后手动选择 adb.exe。");
                if (Directory.Exists(target)) {
                    if (Valid(target)) return Path.Combine(target,Names[0]);
                    throw new Hint("本地 ADB 缓存不完整。未覆盖文件，请自行解压官方 ZIP 并选择 adb.exe。");
                }
                s.Position=0;
                string temp=target+"-"+Guid.NewGuid().ToString("N");
                Directory.CreateDirectory(temp);
                try {
                    using(var z=new ZipArchive(s,ZipArchiveMode.Read)) {
                        foreach(string name in Names) {
                            var item=z.GetEntry("platform-tools/"+name);
                            using(var read=item.Open())
                            using(var dest=new FileStream(Path.Combine(temp,name),FileMode.CreateNew,FileAccess.Write))
                                read.CopyTo(dest);
                        }
                    }
                    if (!Valid(temp)) throw new Hint("解压结果未通过校验，请重新获取官方工具包。");
                    Directory.Move(temp,target);
                } finally {
                    if (Directory.Exists(temp)) {
                        foreach(var n in Names) File.Delete(Path.Combine(temp,n));
                        Directory.Delete(temp);
                    }
                }
            }
            return Path.Combine(target,Names[0]);
        }
        internal static string Find(string selected, string cache, string[] folders) {
            if (!String.IsNullOrEmpty(selected)) {
                if (String.Equals(Path.GetExtension(selected),".zip",StringComparison.OrdinalIgnoreCase))
                    return Unpack(selected,cache);
                if (!String.Equals(Path.GetFileName(selected),"adb.exe",StringComparison.OrdinalIgnoreCase)
                    || !File.Exists(selected)) throw new Hint("请选择 Google 官方的 adb.exe 或原始 ZIP。");
                for(int i=1;i<3;i++) if (!File.Exists(Path.Combine(Path.GetDirectoryName(selected),Names[i])))
                    throw new Hint("缺少配套 DLL。请完整解压 Google 工具包，再选择 adb.exe。");
                return selected; // Only after explicit file selection and confirmation.
            }
            if (Valid(cache)) return Path.Combine(cache,Names[0]);
            var files=new List<string>();
            foreach (var folder in folders) {
                if (String.IsNullOrEmpty(folder)||!Directory.Exists(folder)) continue;
                try {
                    string nested=Path.Combine(folder,"platform-tools");
                    foreach(string dir in new[]{nested,Path.Combine(folder,"platform-tools-latest-windows","platform-tools")})
                        if (Valid(dir)) return Path.Combine(dir,Names[0]);
                    files.AddRange(Directory.GetFiles(folder,"platform-tools*windows*.zip",SearchOption.TopDirectoryOnly));
                } catch (UnauthorizedAccessException) {} catch (IOException) {}
            }
            foreach(string f in files) {
                try {return Unpack(f,cache);} catch (Hint) {} catch (IOException) {} catch (UnauthorizedAccessException) {}
            }
            if(files.Count>0) throw new Hint("找到 ZIP，但未能校验或解压。请点击「选择文件」指定官方 ZIP 或已解压的 adb.exe。");
            return null;
        }
        internal static string Locate(string selected) {
            string local=Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            string cache=Path.Combine(local,"GamePC-USB","platform-tools-37.0.3");
            return Find(selected,cache,new[]{AppDomain.CurrentDomain.BaseDirectory, Downloads(),
                Path.Combine(local,"Android","Sdk"),Environment.GetEnvironmentVariable("ANDROID_SDK_ROOT"),
                Environment.GetEnvironmentVariable("ANDROID_HOME")});
        }
    }
}
