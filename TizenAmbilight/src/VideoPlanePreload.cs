using System;
using System.IO;
using System.Runtime.InteropServices;

namespace TizenAmbilight
{
    public static partial class VideoPlaneCapture
    {
        // ---- Tizen 8 (S90C): the implementation library behind libvideo-capture ----
        // libvideo-capture.so is a thin wrapper that dlopens /prd/usr/lib/libvideo-capture-impl-sec.so and
        // answers -95 ("Non implemented Function") for every call when that load fails. On the S90C it fails
        // only because impl-sec lists libtzcapturec.so as DT_NEEDED and a sideloaded app gets EPERM opening
        // it. impl-sec calls TZCAPTURE_* solely from scaler_capture_secure (protected content); the normal
        // capture is plain DRM ioctls on /dev/dri/card1, which the app may open. The dynamic linker satisfies
        // a DT_NEEDED entry from an already-loaded object of the same soname, so loading a stub
        // libtzcapturec.so (res/, built from native/tzcapturec_stub.c) RTLD_GLOBAL first lets impl-sec load,
        // and its constructor injects the real implementation into libvideo-capture. Measured 2026-11-15 on
        // QE77S90C: rc=0 960x540, ~33 ms per capture. The stub fails every call, so protected content takes
        // the secure branch, fails, and the existing rc=-4 -> sampler fallback still applies.
        const string ImplPath = "/prd/usr/lib/libvideo-capture-impl-sec.so";
        const string TzLib = "libtzcapturec.so";
        const int RTLD_GLOBAL = 0x00100;

        /// <summary>Folder holding the stub libtzcapturec.so (the app's res/). Set before <see cref="Init"/>;
        /// null skips the preload.</summary>
        public static string StubDir;
        /// <summary>What the preload did, for the startup log and telemetry.</summary>
        public static string PreloadStatus = "not attempted";

        /// <summary>Make libvideo-capture-impl-sec.so loadable, using the stub only if the system's own
        /// libtzcapturec.so is refused. Harmless where the system library loads (Tizen 9).</summary>
        static void PreloadImpl()
        {
            if (string.IsNullOrEmpty(StubDir)) { PreloadStatus = "skipped (no StubDir)"; return; }
            string found = FindImplLibs();
            dlerror();
            IntPtr tz = dlopen(TzLib, RTLD_LAZY | RTLD_GLOBAL);
            string tzState = "system";
            if (tz == IntPtr.Zero)
            {
                string sysErr = DlErr();
                tz = dlopen(Path.Combine(StubDir, TzLib), RTLD_NOW | RTLD_GLOBAL);
                tzState = tz != IntPtr.Zero ? "stub (system: " + sysErr + ")" : "stub failed: " + DlErr();
                if (tz == IntPtr.Zero) { PreloadStatus = "tzcapturec " + tzState + " found=[" + found + "]"; return; }
            }
            // The 2021 (Tizen 6.0) firmware ships a versioned name and not necessarily under /prd, so try
            // every plausible spelling and report each outcome: this is a diagnostic path for unknown TVs.
            string[] candidates = {
                "/prd/usr/lib/libvideo-capture-impl-sec.so", "libvideo-capture-impl-sec.so.0.1.0",
                "libvideo-capture-impl-sec.so", "/usr/lib/libvideo-capture-impl-sec.so.0.1.0",
                "/usr/lib/libvideo-capture-impl-sec.so", "/prd/usr/lib/libvideo-capture-impl-sec.so.0.1.0" };
            string tries = "";
            foreach (string c in candidates)
            {
                dlerror();
                IntPtr impl = dlopen(c, RTLD_NOW | RTLD_GLOBAL);
                if (impl != IntPtr.Zero) { tries += c + "=loaded"; break; }
                tries += c + "=" + DlErr() + "; ";
            }
            PreloadStatus = "tzcapturec " + tzState + ", impl-sec " + tries + " found=[" + found + "]";
        }

        /// <summary>Names of capture-related libraries on this TV, so a report shows where the
        /// implementation actually lives.</summary>
        static string FindImplLibs()
        {
            string r = "";
            foreach (string d in new[] { "/usr/lib", "/prd/usr/lib", "/lib", "/usr/lib/arm-linux-gnueabi" })
            {
                try
                {
                    if (!Directory.Exists(d)) continue;
                    foreach (string f in Directory.GetFiles(d))
                    {
                        string n = Path.GetFileName(f);
                        if (n.Contains("video-capture") || n.Contains("tzcapture")) r += f + " ";
                    }
                }
                catch (IOException e) { r += d + ":" + e.GetType().Name + " "; }
                catch (UnauthorizedAccessException e) { r += d + ":" + e.GetType().Name + " "; }
            }
            return r.Length == 0 ? "none" : r.Trim();
        }

        static string DlErr() { IntPtr m = dlerror(); return m == IntPtr.Zero ? "?" : Marshal.PtrToStringAnsi(m); }
    }
}
