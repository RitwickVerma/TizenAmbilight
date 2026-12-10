using System;
using System.Runtime.InteropServices;
using System.Threading;

namespace TizenAmbilight
{
    /// <summary>
    /// The TV's own record of the current content's dynamic range, from the AV output control service
    /// (avocd) through <c>/usr/lib/libavoc.so</c>. Found 2026-11-16 by scanning the S90C firmware
    /// for exported strings; the signature is copied from Samsung's wrapper in Tizen.TV.System.dll
    /// (<c>Interop.Avocd.avoc_get_hdr_type(out AvocHDRTypee)</c>). Measured: rc 0 and under 1 ms per call
    /// from this app, value 1 while the Jellyfin app played an HDR10 file and 0 within one poll of switching
    /// to an SDR file.
    ///
    /// The call is a synchronous request to a system service, so it runs on its own thread, never in the
    /// render loop. If the library or symbol is missing (other models), or the call fails, the poller stops
    /// and <see cref="SignalDetect"/> falls back to guessing from the picture.
    ///
    /// Opt-in: the thread starts only when <c>hdr=2</c> (config or control token) and does not call avocd
    /// while another mode is selected. It is validated on Tizen 8 only, and the black-level and PC-mode
    /// signatures come from disassembly, so the default path never touches avocd.
    /// </summary>
    public static class AvocHdr
    {
        [DllImport("/usr/lib/libavoc.so", CallingConvention = CallingConvention.Cdecl)]
        static extern int avoc_get_hdr_type(out int type);

        // Signatures read from libavoc's disassembly (no Samsung wrapper exists): both send their int
        // arguments to avocd and write one int. Measured 2026-11-16: black level 1 ("Low", limited range,
        // plane black at Y=16) in the Jellyfin app and 2 ("Normal", full range, black at 0) on the PC's HDMI
        // input; pc_mode 0 and 1 respectively.
        [DllImport("/usr/lib/libavoc.so", CallingConvention = CallingConvention.Cdecl)]
        static extern int avoc_get_hdmi_black_level(int a, out int v, int b);
        [DllImport("/usr/lib/libavoc.so", CallingConvention = CallingConvention.Cdecl)]
        static extern int avoc_get_pc_mode(int unused, out int v);

        public static volatile int LastBlackLevel = -1, LastPcMode = -1;

        /// <summary>AvocHDRTypee: 0 SDR, 1 HDR10, 2 HLG, 3 HDR10+, 4 reserved, 5 CUVA, 6 FreeSync, 7 HDR10+ gaming.</summary>
        public static readonly string[] Names = { "sdr", "hdr10", "hlg", "hdr10+", "reserved", "cuva", "freesync", "hdr10+gaming" };

        public static volatile int LastRc = int.MinValue;
        public static volatile int LastType = -1;
        static long _polls, _failures, _maxMs;
        // 64-bit counters written by the poll thread: Interlocked, or a 32-bit ARM reader can see a torn value.
        public static long Polls { get { return Interlocked.Read(ref _polls); } }
        public static long Failures { get { return Interlocked.Read(ref _failures); } }
        public static long MaxMs { get { return Interlocked.Read(ref _maxMs); } }
        public static volatile string Status = "not started";
        /// <summary>Set by the power poll: no avocd requests while the panel is in standby.</summary>
        public static volatile bool Standby;

        static int _started;

        public static void Start(int intervalMs = 500)
        {
            if (Interlocked.Exchange(ref _started, 1) != 0) return;
            Status = "starting";
            var t = new Thread(() => Loop(intervalMs)) { IsBackground = true, Name = "avoc-hdr" };
            t.Start();
        }

        static void Loop(int intervalMs)
        {
            int consecutiveFail = 0;
            while (true)
            {
                if (Standby || SignalDetect.HdrMode != 2) { Thread.Sleep(2000); continue; }
                try
                {
                    var sw = System.Diagnostics.Stopwatch.StartNew();
                    int type;
                    int rc = avoc_get_hdr_type(out type);
                    long ms = sw.ElapsedMilliseconds;
                    Interlocked.Increment(ref _polls);
                    if (ms > MaxMs) Interlocked.Exchange(ref _maxMs, ms);
                    LastRc = rc;
                    if (rc == 0 && type >= 0 && type < 64)
                    {
                        consecutiveFail = 0;
                        if (type != LastType)
                            Ambilight.L("avoc: content " + Name(LastType) + " -> " + Name(type));
                        LastType = type;
                        SignalDetect.ExternalType = type;
                        SignalDetect.ExternalSeen(Environment.TickCount64);
                        Status = "ok";
                    }
                    else
                    {
                        Interlocked.Increment(ref _failures);
                        if (++consecutiveFail >= 3) { SignalDetect.ExternalType = -1; Status = "rc " + rc; }
                    }
                }
                // justified: an unhandled exception on this thread would take the service down
                catch (Exception e)
                {
                    // DllNotFound / EntryPointNotFound: this firmware has no AVOC; picture detection only.
                    SignalDetect.ExternalType = -1;
                    Status = "unavailable: " + e.GetType().Name;
                    Ambilight.L("avoc: " + Status + " " + e.Message);
                    return;
                }
                PollRange();
                Thread.Sleep(consecutiveFail > 0 ? 2000 : intervalMs);
            }
        }

        /// <summary>Black level 1 = limited, 2 = full; anything else (or a failed call) leaves the range to
        /// the picture guess. Failures here never stop the HDR poll.</summary>
        static void PollRange()
        {
            PollBlackLevel();
            PollPcMode();   // telemetry only, so its absence must not cost the black level
        }

        static bool _noBlackLevel, _noPcMode;

        static void PollBlackLevel()
        {
            if (_noBlackLevel) return;
            try
            {
                int v;
                int rc = avoc_get_hdmi_black_level(0, out v, 0);
                int bl = rc == 0 ? v : -1;
                if (bl != LastBlackLevel) Ambilight.L("avoc: black level " + LastBlackLevel + " -> " + bl);
                LastBlackLevel = bl;
                SignalDetect.ExternalLimited = bl == 1 ? 1 : bl == 2 ? 0 : -1;
            }
            // A missing symbol or a failing call both disable this one call, logged once.
            // justified: like the hdr call, any exception here would end the poll thread and the service
            catch (Exception e)
            {
                _noBlackLevel = true;
                SignalDetect.ExternalLimited = -1;
                Ambilight.L("avoc: black level disabled: " + e.GetType().Name + " " + e.Message);
            }
        }

        static void PollPcMode()
        {
            if (_noPcMode) return;
            try
            {
                int pc;
                LastPcMode = avoc_get_pc_mode(0, out pc) == 0 ? pc : -1;
            }
            // justified: see PollBlackLevel.
            catch (Exception e)
            {
                _noPcMode = true;
                LastPcMode = -1;
                Ambilight.L("avoc: pc mode disabled: " + e.GetType().Name + " " + e.Message);
            }
        }

        public static string Name(int t) { return t >= 0 && t < Names.Length ? Names[t] : t.ToString(); }
    }
}
