using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using TizenAmbilight;

namespace DecoderSelfTest
{
    /// <summary>
    /// Runs the SAME decoder the TV app uses and byte-compares its output against PNGs produced
    /// by a completely independent implementation (a hand-written Python/zlib encoder that also
    /// emits the expected decoded bytes). Exits non-zero if anything fails.
    /// </summary>
    static class SelfTestMain
    {
        static int _fail;
        static int _pass;

        static void Check(bool ok, string what, string detail)
        {
            if (ok) { _pass++; Console.WriteLine("  PASS  " + what + (detail.Length > 0 ? "  [" + detail + "]" : "")); }
            else { _fail++; Console.WriteLine("  FAIL  " + what + "  [" + detail + "]"); }
        }

        static int Main(string[] args)
        {
            string dataDir = Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "testdata");
            if (!Directory.Exists(dataDir))
                dataDir = Path.Combine(Directory.GetCurrentDirectory(), "testdata");
            dataDir = Path.GetFullPath(dataDir);

            Console.WriteLine("== TizenAmbilight PNG decoder self-test ==");
            Console.WriteLine("testdata: " + dataDir);
            Console.WriteLine();

            // ============================================================ 1. PNG decode vs reference
            Console.WriteLine("[1] PNG decode vs independent reference encoder");
            string manifestPath = Path.Combine(dataDir, "manifest.json");
            Check(File.Exists(manifestPath), "manifest.json present", manifestPath);
            string manifest = File.ReadAllText(manifestPath);

            var names = new List<string>();
            int mp = 0;
            while (true)
            {
                int a = manifest.IndexOf("\"name\"", mp, StringComparison.Ordinal);
                if (a < 0) break;
                int q1 = manifest.IndexOf('"', manifest.IndexOf(':', a) + 1);
                int q2 = manifest.IndexOf('"', q1 + 1);
                names.Add(manifest.Substring(q1 + 1, q2 - q1 - 1));
                mp = q2 + 1;
            }
            Check(names.Count >= 5, "manifest lists test cases", names.Count + " cases");

            foreach (string name in names)
            {
                string pngPath = Path.Combine(dataDir, name + ".png");
                string rgbaPath = Path.Combine(dataDir, name + ".rgba");
                if (!File.Exists(pngPath) || !File.Exists(rgbaPath))
                {
                    Check(false, name, "missing png or rgba");
                    continue;
                }

                byte[] expected = File.ReadAllBytes(rgbaPath);
                var sw = Stopwatch.StartNew();
                PngImage img;
                try { img = PngDecoder.DecodeFile(pngPath); }
                catch (Exception e) { Check(false, name, "decode threw " + e.GetType().Name + ": " + e.Message); continue; }
                sw.Stop();

                if (img.Rgba.Length != expected.Length)
                {
                    Check(false, name, "decoded " + img.Rgba.Length + " bytes, expected " + expected.Length);
                    continue;
                }

                int firstDiff = -1;
                for (int i = 0; i < expected.Length; i++)
                    if (img.Rgba[i] != expected[i]) { firstDiff = i; break; }

                bool ok = firstDiff < 0;
                string detail = img.Width + "x" + img.Height + " " + expected.Length + " bytes, " +
                                sw.Elapsed.TotalMilliseconds.ToString("0.00") + " ms";
                if (!ok) detail += ", FIRST DIFF at byte " + firstDiff + ": got 0x" +
                                   img.Rgba[firstDiff].ToString("x2") + " want 0x" + expected[firstDiff].ToString("x2");
                Check(ok, name, detail);
            }

            // ============================================================ 2. embedded in-app self-test
            Console.WriteLine();
            Console.WriteLine("[2] embedded in-app self-test (the exact string the TV reports at startup)");
            string verdict = PngSelfTest.Run();
            Check(verdict.StartsWith("PASS"), "PngSelfTest.Run()", verdict);

            // ============================================================ 3. negative cases
            Console.WriteLine();
            Console.WriteLine("[3] decoder must reject what it does not support");
            {
                byte[] good = File.ReadAllBytes(Path.Combine(dataDir, names[0] + ".png"));

                byte[] badSig = (byte[])good.Clone();
                badSig[1] = 0x00;
                Check(Throws(() => PngDecoder.Decode(badSig)), "corrupt signature rejected", "signature byte 1 zeroed");

                byte[] trunc = new byte[good.Length / 2];
                Array.Copy(good, trunc, trunc.Length);
                Check(Throws(() => PngDecoder.Decode(trunc)), "truncated file rejected", trunc.Length + " of " + good.Length + " bytes");

                Check(Throws(() => PngDecoder.Decode(new byte[] { 1, 2, 3 })), "runt buffer rejected", "3 bytes");

                // bit depth 16 -> must be refused (colour type 6, bit depth 16 is legal PNG, unsupported here)
                byte[] depth16 = (byte[])good.Clone();
                depth16[24] = 16;   // IHDR: 8 sig + 4 len + 4 type + 4 w + 4 h + bitdepth at offset 24
                Check(Throws(() => PngDecoder.Decode(depth16)), "bit depth 16 rejected", "IHDR bit depth patched to 16");
            }

            // ============================================================ 4. zone layout
            Console.WriteLine();
            Console.WriteLine("[4] zone layout (73 zones) and zone-colour extraction");
            var layout = new ZoneLayout(960, 540, 73, 0.08);
            Check(layout.Total == 73, "zone count is 73", layout.Total.ToString());
            Check(layout.LeftCount == 13 && layout.TopCount == 23 &&
                  layout.RightCount == 13 && layout.BottomCount == 24,
                  "split is left 13 / top 23 / right 13 / bottom 24",
                  layout.LeftCount + "/" + layout.TopCount + "/" + layout.RightCount + "/" + layout.BottomCount);
            Check(layout.Zones.Length == 73, "zone array length 73", layout.Zones.Length.ToString());
            Check(layout.Zones[0].Edge == "top" && layout.Zones[22].Edge == "top" &&
                  layout.Zones[23].Edge == "right" && layout.Zones[35].Edge == "right" &&
                  layout.Zones[36].Edge == "bottom" && layout.Zones[59].Edge == "bottom" &&
                  layout.Zones[60].Edge == "left" && layout.Zones[72].Edge == "left",
                  "walk order is top -> right -> bottom -> left",
                  layout.Zones[0].Edge + "->" + layout.Zones[23].Edge + "->" +
                  layout.Zones[36].Edge + "->" + layout.Zones[60].Edge);
            Check(layout.BandX == 77 && layout.BandY == 43, "border band is 8% of each dimension (rounded)",
                  layout.BandX + "x" + layout.BandY + " px = " +
                  (100.0 * layout.BandX / 960).ToString("0.0") + "% x " +
                  (100.0 * layout.BandY / 540).ToString("0.0") + "%");
            Check(layout.BandX >= 0.06 * 960 && layout.BandX <= 0.10 * 960 &&
                  layout.BandY >= 0.06 * 540 && layout.BandY <= 0.10 * 540,
                  "band sits inside the requested 6-10% range", "inward from the edge");

            // left band pure red, everything else black: every LEFT zone must read exactly red
            {
                var img = SolidImage(100, 100, 0, 0, 0);
                for (int y = 0; y < 100; y++)
                    for (int x = 0; x < new ZoneLayout(100, 100, 73, 0.08).BandX; x++)
                        SetPixel(img, x, y, 255, 0, 0);

                var l2 = new ZoneLayout(100, 100, 73, 0.08);
                ZoneColors c = l2.Extract(img);
                bool allRed = true;
                for (int i = 0; i < l2.Total; i++)
                {
                    if (l2.Zones[i].Edge != "left") continue;
                    if (c.R[i] != 255 || c.G[i] != 0 || c.B[i] != 0) { allRed = false; break; }
                }
                Check(allRed, "every left-edge zone reads the left border band exactly (255,0,0)",
                      "left zones = " + l2.LeftCount);

                // and the image CENTRE must never be sampled: make the centre white, re-extract,
                // and confirm no zone changes.
                for (int y = 30; y < 70; y++)
                    for (int x = 30; x < 70; x++)
                        SetPixel(img, x, y, 255, 255, 255);
                ZoneColors c2 = l2.Extract(img);
                bool unchanged = true;
                for (int i = 0; i < l2.Total; i++)
                    if (c.R[i] != c2.R[i] || c.G[i] != c2.G[i] || c.B[i] != c2.B[i]) { unchanged = false; break; }
                Check(unchanged, "centre pixels are never sampled (centre painted white, no zone changed)", "");
            }

            // ============================================================ 5. smoothing + DRGB
            Console.WriteLine();
            Console.WriteLine("[5] temporal smoothing and the DRGB packet builder");
            {
                var a = new ZoneColors(3);
                a.R[0] = 100; a.G[0] = 200; a.B[0] = 0;
                a.R[1] = 0; a.G[1] = 0; a.B[1] = 0;
                a.R[2] = 255; a.G[2] = 255; a.B[2] = 255;

                var raw = new ZoneColors(3);
                raw.R[0] = 200; raw.G[0] = 100; raw.B[0] = 100;
                raw.R[1] = 50; raw.G[1] = 50; raw.B[1] = 50;
                raw.R[2] = 0; raw.G[2] = 0; raw.B[2] = 0;

                a.SmoothTowards(raw, 0.5);
                // 0.5*200 + 0.5*100 = 150 ; 0.5*100+0.5*200 = 150 ; 0.5*100+0.5*0 = 50
                Check(a.R[0] == 150 && a.G[0] == 150 && a.B[0] == 50, "EMA alpha=0.5 arithmetic",
                      "(" + a.R[0] + "," + a.G[0] + "," + a.B[0] + ")");
                Check(a.R[1] == 25 && a.R[2] == 128, "EMA on the other channels",
                      "R1=" + a.R[1] + " R2=" + a.R[2]);

                var cols = new ZoneColors(73);
                for (int i = 0; i < 73; i++) { cols.R[i] = (byte)i; cols.G[i] = (byte)(255 - i); cols.B[i] = 7; }
                byte[] p = WledOutput.BuildDrgb(cols, 1);
                Check(p.Length == 221, "DRGB payload is 2 + 73*3 = 221 bytes", p.Length.ToString());
                Check(p[0] == 0x02, "DRGB protocol byte is 0x02", "0x" + p[0].ToString("x2"));
                Check(p[1] == 1, "DRGB timeout byte", p[1].ToString());
                Check(p[2] == 0 && p[3] == 255 && p[4] == 7, "LED 0 RGB at offsets 2,3,4",
                      p[2] + "," + p[3] + "," + p[4]);
                Check(p[2 + 72 * 3] == 72 && p[2 + 72 * 3 + 1] == 183, "LED 72 RGB at the end",
                      p[2 + 72 * 3] + "," + p[2 + 72 * 3 + 1] + "," + p[2 + 72 * 3 + 2]);
            }

            // ============================================================ 6. json + delta
            Console.WriteLine();
            Console.WriteLine("[6] JSON writer and smoothed-vs-raw delta");
            {
                var o = new Dictionary<string, object>
                {
                    { "s", "a\"b\n" }, { "n", 42L }, { "d", 0.5 }, { "b", true },
                    { "list", new List<object> { 1L, "x" } },
                    { "nested", new Dictionary<string, object> { { "k", null } } },
                };
                string j = Json.ToJson(o);
                Check(j.Contains("\"s\":\"a\\\"b\\n\"") && j.Contains("\"n\":42") &&
                      j.Contains("\"b\":true") && j.Contains("\"list\":[1,\"x\"]") &&
                      j.Contains("\"k\":null"), "JSON escapes and shapes look right", j);

                var x = new ZoneColors(2); x.R[0] = 10; x.G[0] = 20; x.B[0] = 30;
                var y = new ZoneColors(2); y.R[0] = 20; y.G[0] = 20; y.B[0] = 30;
                double d = Colors.MeanDelta(x, y);
                Check(Math.Abs(d - (10.0 / 6.0)) < 1e-9, "mean delta over all channels",
                      d.ToString("0.0000"));
            }

            // ============================================================ 7. zone -> LED mapping
            Console.WriteLine();
            Console.WriteLine("[7] DRGB zone -> LED mapping (offset, reverse, black tail)");
            {
                var z = new ZoneColors(10);
                for (int i = 0; i < 10; i++) { z.R[i] = (byte)(10 + i); z.G[i] = (byte)(10 + i); z.B[i] = (byte)(10 + i); }
                // gain 1, gamma 1, black 0 is the identity tone curve, so output bytes are zone bytes.
                byte[] m = WledOutput.BuildDrgbMapped(z, 2, 1.0, 1.0, 0.0, 3, false, 12);
                Check(m.Length == 2 + 12 * 3, "payload sized to ledCount, not zone count", m.Length.ToString());
                Check(m[2] == 13 && m[2 + 6 * 3] == 19 && m[2 + 7 * 3] == 10,
                      "offset 3: LED 0 shows zone 3 and the ring wraps",
                      m[2] + "," + m[2 + 6 * 3] + "," + m[2 + 7 * 3]);
                Check(m[2 + 10 * 3] == 0 && m[2 + 11 * 3 + 2] == 0, "LEDs past the zone count are sent black",
                      m[2 + 10 * 3] + "," + m[2 + 11 * 3 + 2]);
                byte[] rv = (byte[])WledOutput.BuildDrgbMapped(z, 2, 1.0, 1.0, 0.0, 0, true, 10).Clone();
                Check(rv[2] == 10 && rv[2 + 1 * 3] == 19 && rv[2 + 9 * 3] == 11,
                      "reverse runs the ring the other way from zone 0",
                      rv[2] + "," + rv[2 + 3] + "," + rv[2 + 27]);
                Check(WledOutput.BuildBlackout(5).Length == 17 && WledOutput.BuildBlackout(5)[1] == WledOutput.BlackoutTimeoutSeconds,
                      "blackout packet: 5 LEDs, blackout timeout byte", "");
                Check(2 + WledOutput.MaxDrgbLeds * 3 <= 1472, "DRGB LED cap fits one 1472-byte UDP payload",
                      (2 + WledOutput.MaxDrgbLeds * 3).ToString());
            }

            // ============================================================ 8. config.json
            Console.WriteLine();
            Console.WriteLine("[8] config.json parser");
            {
                var c = ConfigFile.Parse("\uFEFF{ \"wledIp\": \"10.0.0.5\", \"ledCount\": 120, \"hdr\": false,\n" +
                                         " \"gamma\": \"1.3\", \"_comment\": \"x\", \"esc\": \"a\\\"b\\u0041\" }");
                ConfigFile.Set(c);
                string sv; double dv;
                Check(ConfigFile.TryGetString("wledIp", out sv) && sv == "10.0.0.5", "string value", sv);
                Check(ConfigFile.TryGetDouble("ledCount", out dv) && dv == 120, "number value", dv.ToString());
                Check(ConfigFile.TryGetDouble("hdr", out dv) && dv == 0, "boolean reads as 0/1", dv.ToString());
                Check(ConfigFile.TryGetDouble("gamma", out dv) && Math.Abs(dv - 1.3) < 1e-12, "numeric string reads as a number", dv.ToString());
                Check(!ConfigFile.TryGetString("_comment", out sv), "_-prefixed keys are ignored", sv ?? "absent");
                Check(ConfigFile.TryGetString("esc", out sv) && sv == "a\"bA", "string escapes", sv);
                Check(!ConfigFile.TryGetDouble("missing", out dv), "missing key falls back to default", "");
                Check(Throws(() => ConfigFile.Parse("{ \"a\": 1, }")), "trailing comma rejected", "");
                Check(Throws(() => ConfigFile.Parse("{ \"a\": [1] }")), "nested array rejected", "");
                Check(Throws(() => ConfigFile.Parse("{ \"a\": 1 } x")), "trailing content rejected", "");
                Check(Throws(() => ConfigFile.Parse("{ \"a\": nan }")), "bare NaN rejected", "");
                var nanStr = ConfigFile.Parse("{ \"a\": \"NaN\" }");
                ConfigFile.Set(nanStr);
                Check(!ConfigFile.TryGetDouble("a", out dv), "\"NaN\" string is refused as a number", "");

                string example = Path.GetFullPath(Path.Combine(dataDir, "..", "..", "TizenAmbilight", "config.example.json"));
                bool exOk = false; string exErr = "";
                try { exOk = ConfigFile.Parse(File.ReadAllText(example)).ContainsKey("wledIp"); }
                catch (Exception e) { exErr = e.Message; }
                Check(exOk, "config.example.json parses and names wledIp", exErr == "" ? example : exErr);

                string missing = Path.Combine(Path.GetTempPath(), "amb-no-such-config.json");
                ConfigFile.Load(missing);
                Check(ConfigFile.Source == "none" && ConfigFile.Count == 0, "missing file loads nothing, no error", ConfigFile.Source);
                string bad = Path.Combine(Path.GetTempPath(), "amb-bad-config-" + Guid.NewGuid().ToString("N") + ".json");
                File.WriteAllText(bad, "{ \"wledIp\": ");
                ConfigFile.Load(bad);
                File.Delete(bad);
                Check(ConfigFile.Source.StartsWith("error:") && ConfigFile.Count == 0,
                      "malformed file is reported and ignored as a whole", ConfigFile.Source);
            }

            // ============================================================ 9. TV power-state parsing
            Console.WriteLine();
            Console.WriteLine("[9] TV local-API PowerState extraction");
            {
                Check(PowerStateProbe.ExtractStringValue("{\"device\":{\"PowerState\": \"standby\"}}", "PowerState") == "standby",
                      "nested PowerState string found", "");
                Check(PowerStateProbe.ExtractStringValue("{\"PowerState\":null,\"Version\":\"2.0\"}", "PowerState") == null,
                      "non-string value returns null, not the next key", "");
                Check(PowerStateProbe.ExtractStringValue("{}", "PowerState") == null, "absent key returns null", "");
            }

            // ============================================================ 11. HDR decode against measured patches
            // Plane Y/U/V measured on a QE77S90C (PC HDMI input, KDE HDR desktop) for full-screen sRGB patches,
            // 2026-11-15. The decode must give the patch back, within a tolerance for 8-bit plane rounding.
            Console.WriteLine();
            Console.WriteLine("[11] HDR (PQ, BT.2020) decode of measured S90C patches");
            {
                var patches = new[] {
                    new { name = "white", yuv = new[] { 148.0, 128, 128 }, want = new[] { 255, 255, 255 }, tol = 6 },
                    new { name = "grey 50%", yuv = new[] { 106.0, 128, 128 }, want = new[] { 128, 128, 128 }, tol = 2 },
                    new { name = "grey 25%", yuv = new[] { 71.0, 128, 128 }, want = new[] { 64, 64, 64 }, tol = 2 },
                    new { name = "red", yuv = new[] { 95.73, 107, 154 }, want = new[] { 255, 0, 0 }, tol = 40 },
                    new { name = "green", yuv = new[] { 125.03, 104, 117 }, want = new[] { 0, 255, 0 }, tol = 45 },
                    new { name = "blue", yuv = new[] { 70.76, 168, 136 }, want = new[] { 0, 0, 255 }, tol = 62 },
                    new { name = "yellow", yuv = new[] { 141.09, 101, 130.38 }, want = new[] { 255, 255, 0 }, tol = 28 },
                };
                bool prev = VideoPlaneCapture.LinearHdrDecode; double prevPeak = VideoPlaneCapture.HdrPeakNits;
                VideoPlaneCapture.LinearHdrDecode = true; VideoPlaneCapture.HdrPeakNits = 203.0;
                foreach (var p in patches)
                {
                    double y = p.yuv[0], cb = p.yuv[1] - 128, cr = p.yuv[2] - 128;
                    int r, g, b;
                    VideoPlaneCapture.PqDecodeLinear(y + 1.4746 * cr, y - 0.164553 * cb - 0.571353 * cr, y + 1.8814 * cb, true, out r, out g, out b);
                    int err = Math.Max(Math.Abs(r - p.want[0]), Math.Max(Math.Abs(g - p.want[1]), Math.Abs(b - p.want[2])));
                    Check(err <= p.tol, p.name + " decodes to the patch", r + "," + g + "," + b + " max err " + err);
                    // The tolerances are fitted to this decode, so also check saturation directly: the old
                    // code-domain path kept a third of it (red 135/66/42, blue 54/34/93) and must fail here.
                    if (p.name == "red")
                        Check(r - Math.Max(g, b) >= 180, "red keeps its saturation (R - max(G,B) >= 180)", (r - Math.Max(g, b)).ToString());
                    if (p.name == "blue")
                        Check(b - Math.Max(r, g) >= 160, "blue keeps its saturation (B - max(R,G) >= 160)", (b - Math.Max(r, g)).ToString());
                }
                VideoPlaneCapture.LinearHdrDecode = prev; VideoPlaneCapture.HdrPeakNits = prevPeak;
            }

            // Plane values read on the S90C's Jellyfin app with an SDR (BT.709, limited range) file, 2026-11-16.
            Console.WriteLine();
            Console.WriteLine("[12] SDR (BT.709, limited range) decode of measured Jellyfin patches");
            {
                var patches = new[] {
                    new { name = "black", yuv = new[] { 16, 128, 128 }, want = new[] { 0, 0, 0 }, tol = 1 },
                    new { name = "grey 50%", yuv = new[] { 126, 128, 128 }, want = new[] { 128, 128, 128 }, tol = 3 },
                    new { name = "grey 25%", yuv = new[] { 71, 128, 128 }, want = new[] { 64, 64, 64 }, tol = 3 },
                    new { name = "green", yuv = new[] { 172, 42, 27 }, want = new[] { 0, 255, 0 }, tol = 4 },
                    new { name = "blue", yuv = new[] { 32, 239, 118 }, want = new[] { 0, 0, 255 }, tol = 6 },
                };
                VideoPlaneCapture.InputLimited = true;
                // The shadow chroma fade stays on: saturated blue sits at Y=32, inside its band, and must
                // keep its colour (it came out 6,6,183 when the fade scaled chroma).
                foreach (var p in patches)
                {
                    byte r, g, b;
                    VideoPlaneCapture.YuvToRgb(p.yuv[0], p.yuv[1], p.yuv[2], 1.0, 1, 1, 1, false, true, out r, out g, out b);
                    int err = Math.Max(Math.Abs(r - p.want[0]), Math.Max(Math.Abs(g - p.want[1]), Math.Abs(b - p.want[2])));
                    Check(err <= p.tol, p.name + " decodes to the patch", r + "," + g + "," + b + " max err " + err);
                }
                VideoPlaneCapture.InputLimited = false;
            }

            // Issue #27: Samsung Q60T (2020, Tizen 5.5), an Apple TV playing a Rec.709 SDR clip over HDMI. The plane
            // arrives as full-range BT.2020/PQ, so the default hdr=1 path must decode it. Plane zone means (Y,Cb,Cr)
            // measured by the reporter; his host build of the same approach gave red 255,22,0 at the WLED packet.
            Console.WriteLine();
            Console.WriteLine("[14] hdr=1 decode of the Q60T (2020, Tizen 5.5) SDR patches captured as BT.2020/PQ (issue #27)");
            {
                var patches = new[] {
                    new { name = "red", yuv = new[] { 95, 107, 155 } },
                    new { name = "green", yuv = new[] { 135, 103, 117 } },
                    new { name = "blue", yuv = new[] { 62, 172, 136 } },
                    new { name = "white", yuv = new[] { 148, 128, 128 } },
                };
                bool prevLin = VideoPlaneCapture.LinearHdrDecode, prevLim = VideoPlaneCapture.InputLimited;
                double prevPeak = VideoPlaneCapture.HdrPeakNits;
                VideoPlaneCapture.LinearHdrDecode = true; VideoPlaneCapture.InputLimited = false; VideoPlaneCapture.HdrPeakNits = 203.0;
                var got = new Dictionary<string, int[]>();
                foreach (var p in patches)
                {
                    byte r, g, b;
                    // The app's own call for hdr=1: PQ decode with BT.2020 -> 709 in linear light.
                    VideoPlaneCapture.YuvToRgb(p.yuv[0], p.yuv[1], p.yuv[2], 1.0, 1, 1, 1, true, true, out r, out g, out b);
                    got[p.name] = new[] { (int)r, (int)g, (int)b };
                    Console.WriteLine("        " + p.name + " -> " + r + "," + g + "," + b);
                }
                int[] red = got["red"], green = got["green"], blue = got["blue"], white = got["white"];
                Check(red[0] >= 240 && red[1] <= 40 && red[2] <= 10, "red is saturated red (reporter: about 255,22,0)", string.Join(",", red));
                Check(green[1] >= 200 && green[1] - Math.Max(green[0], green[2]) >= 100, "green has a dominant G", string.Join(",", green));
                Check(blue[2] >= 200 && blue[2] - Math.Max(blue[0], blue[1]) >= 100, "blue has a dominant B", string.Join(",", blue));
                int wSpread = Math.Max(white[0], Math.Max(white[1], white[2])) - Math.Min(white[0], Math.Min(white[1], white[2]));
                Check(wSpread <= 4 && white[0] >= 200, "white is neutral (spread <= 4 codes)", string.Join(",", white) + " spread " + wSpread);
                VideoPlaneCapture.LinearHdrDecode = prevLin; VideoPlaneCapture.InputLimited = prevLim; VideoPlaneCapture.HdrPeakNits = prevPeak;
            }

            Console.WriteLine();
            Console.WriteLine("[13] SDR/HDR and range detection from the luma histogram");
            {
                // Defaults and forced modes keep the behaviour from before detection existed.
                SignalDetect.Reset();
                Check(SignalDetect.HdrMode == 1 && SignalDetect.UseHdr && !SignalDetect.UseLimited, "default is pq/full", SignalDetect.Describe());
                SignalDetect.ExternalType = 0; SignalDetect.ExternalLimited = 1;
                Check(SignalDetect.UseHdr && !SignalDetect.UseLimited, "default ignores the tv values", SignalDetect.Describe());
                SignalDetect.HdrMode = 0; Check(!SignalDetect.UseHdr && SignalDetect.UseLimited, "hdr=0 is sdr/limited", SignalDetect.Describe());
                SignalDetect.HdrMode = 2;
                // A hung avocd stops refreshing the TV's values; they must not be trusted forever.
                SignalDetect.ExternalSeen(1000);
                SignalDetect.ExpireExternal(1000 + SignalDetect.ExternalStaleMs);
                Check(SignalDetect.ExternalType == 0, "fresh tv values are kept", SignalDetect.Describe());
                SignalDetect.ExpireExternal(1001 + SignalDetect.ExternalStaleMs);
                Check(SignalDetect.ExternalType == -1 && SignalDetect.ExternalLimited == -1, "stale tv values are dropped", SignalDetect.Describe());
                Func<int, int, int, int[]> hist = (lowVal, highVal, highCount) =>
                {
                    var h = new int[256]; h[lowVal] += 1000; h[110] += 8000 - highCount; h[highVal] += highCount; return h;
                };
                SignalDetect.Reset();
                long t = 0;
                // PC HDR: black 0, white 148. Stays PQ/full.
                for (int i = 0; i < 20; i++) SignalDetect.ObserveHistogram(hist(0, 148, 400), 9000, t += 50);
                Check(SignalDetect.DetHdr && !SignalDetect.DetLimited, "PC HDR frames stay pq/full", SignalDetect.Describe());
                // Jellyfin SDR: black 16, white 235.
                for (int i = 0; i < 20; i++) SignalDetect.ObserveHistogram(hist(16, 235, 400), 9000, t += 50);
                Check(!SignalDetect.DetHdr && SignalDetect.DetLimited, "SDR app frames become sdr/limited", SignalDetect.Describe());
                // A dark SDR scene keeps SDR for HdrReturnMs, then falls back to PQ.
                for (int i = 0; i < 20; i++) SignalDetect.ObserveHistogram(hist(16, 120, 400), 9000, t += 50);
                Check(!SignalDetect.DetHdr, "dark scene keeps sdr briefly", SignalDetect.Describe());
                SignalDetect.ObserveHistogram(hist(16, 120, 400), 9000, t += SignalDetect.HdrReturnMs);
                Check(SignalDetect.DetHdr && SignalDetect.DetLimited, "long dark scene returns to pq, range kept", SignalDetect.Describe());
                // A small bright highlight (0.1% of the frame) is not SDR evidence.
                for (int i = 0; i < 20; i++) SignalDetect.ObserveHistogram(hist(16, 235, 9), 9000, t += 50);
                Check(SignalDetect.DetHdr, "a 0.1% highlight is not SDR evidence", SignalDetect.Describe());
                // Back to the PC: true black flips range to full within two frames.
                SignalDetect.ObserveHistogram(hist(0, 148, 400), 9000, t += 50);
                SignalDetect.ObserveHistogram(hist(0, 148, 400), 9000, t += 50);
                Check(!SignalDetect.DetLimited, "black at 0 means full range", SignalDetect.Describe());
                // The TV's own flag (AVOC) overrides the picture guess in mode 2, and only there.
                SignalDetect.HdrMode = 2;
                SignalDetect.ExternalType = 0; Check(!SignalDetect.UseHdr, "tv says SDR -> sdr path", SignalDetect.Describe());
                SignalDetect.ExternalType = 1; Check(SignalDetect.UseHdr, "tv says HDR10 -> pq path", SignalDetect.Describe());
                SignalDetect.ExternalType = 2; Check(!SignalDetect.UseHdr, "tv says HLG -> gamma (sdr) path", SignalDetect.Describe());
                SignalDetect.HdrMode = 1; SignalDetect.ExternalType = 0; Check(SignalDetect.UseHdr, "hdr=1 forces pq over the tv flag", SignalDetect.Describe());
                SignalDetect.HdrMode = 2; SignalDetect.ExternalType = -1;
                // The TV's black level decides the range in range mode 0, before any black frame is seen.
                SignalDetect.Reset();
                SignalDetect.ExternalLimited = 1; Check(SignalDetect.UseLimited, "tv black level Low -> limited", SignalDetect.Describe());
                SignalDetect.ExternalLimited = 0; SignalDetect.ObserveHistogram(hist(16, 235, 400), 9000, 1);
                Check(!SignalDetect.UseLimited, "tv black level Normal -> full", SignalDetect.Describe());
                SignalDetect.RangeMode = 2; Check(SignalDetect.UseLimited, "range=2 forces limited", SignalDetect.Describe());
                SignalDetect.RangeMode = 0;
                SignalDetect.HdrMode = 1;
                SignalDetect.Reset();
            }

            Console.WriteLine();
            Console.WriteLine("==================================================");
            TestScreenEdges();
            TestEmptyPlane();

            // ============================================================ shadow chroma fade
            Console.WriteLine("[cf] shadow chroma fade");
            {
                byte r, g, b, r2, g2, b2;
                // measured TV bias at true black: V 1-3 codes low. Must decode NEUTRAL, not green.
                VideoPlaneCapture.YuvToRgb(16, 128, 125, 1.0, 1, 1, 1, true, true, out r, out g, out b);
                Check(r == g && g == b, "true black with biased V decodes neutral", r + "," + g + "," + b);
                VideoPlaneCapture.YuvToRgb(24, 129, 125, 1.0, 1, 1, 1, true, true, out r, out g, out b);
                Check(Math.Abs(r - g) <= 1 && Math.Abs(g - b) <= 1, "dark-film shadow bias stays ~neutral", r + "," + g + "," + b);
                // mid-band (Y=30, weight ~0.57): the cast is reduced, not removed (18/22/22 vs 13/23/23 fade off)
                VideoPlaneCapture.YuvToRgb(30, 129, 125, 1.0, 1, 1, 1, true, true, out r, out g, out b);
                double hi0 = VideoPlaneCapture.ChromaFadeHi; VideoPlaneCapture.ChromaFadeHi = 0;
                VideoPlaneCapture.YuvToRgb(30, 129, 125, 1.0, 1, 1, 1, true, true, out r2, out g2, out b2);
                VideoPlaneCapture.ChromaFadeHi = hi0;
                Check(g - r <= 4 && 2 * (g - r) <= g2 - r2, "mid-band shadow cast reduced (Y=30)", r + "," + g + "," + b + " vs fade off " + r2 + "," + g2 + "," + b2);
                // above the band the fade must be bit-identical to no fade
                double lo = VideoPlaneCapture.ChromaFadeLo, hi = VideoPlaneCapture.ChromaFadeHi;
                VideoPlaneCapture.YuvToRgb(90, 100, 170, 1.0, 1, 1, 1, true, true, out r, out g, out b);
                VideoPlaneCapture.ChromaFadeHi = 0; // disabled
                VideoPlaneCapture.YuvToRgb(90, 100, 170, 1.0, 1, 1, 1, true, true, out r2, out g2, out b2);
                Check(r == r2 && g == g2 && b == b2, "bright colour untouched by fade", r + "," + g + "," + b + " vs " + r2 + "," + g2 + "," + b2);
                // disabled fade reproduces the green cast (proves the test can fail)
                VideoPlaneCapture.YuvToRgb(24, 129, 125, 1.0, 1, 1, 1, true, true, out r2, out g2, out b2);
                Check(g2 > r2, "fade off: biased shadow decodes green (control)", r2 + "," + g2 + "," + b2);
                VideoPlaneCapture.ChromaFadeHi = hi; VideoPlaneCapture.ChromaFadeLo = lo;
                // a REAL colour at low luma is not a bias: saturated blue (BT.709 limited, Y=32) keeps its chroma.
                // Decoded as limited range, which is what those codes are.
                bool limPrev = VideoPlaneCapture.InputLimited;
                VideoPlaneCapture.InputLimited = true;
                VideoPlaneCapture.YuvToRgb(32, 240, 118, 1.0, 1, 1, 1, false, false, out r, out g, out b);
                VideoPlaneCapture.ChromaFadeHi = 0;
                VideoPlaneCapture.YuvToRgb(32, 240, 118, 1.0, 1, 1, 1, false, false, out r2, out g2, out b2);
                VideoPlaneCapture.ChromaFadeHi = hi;
                Check(r == r2 && g == g2 && b == b2, "saturated blue near black keeps its chroma", r + "," + g + "," + b + " vs fade off " + r2 + "," + g2 + "," + b2);
                // the fade is keyed on range-expanded luma: limited Y=30 is expanded 16.3, below the band, so the
                // whole 3-code bias goes. Keyed on the raw code (30, mid-band) only ~1.7 codes would go.
                VideoPlaneCapture.YuvToRgb(30, 128, 125, 1.0, 1, 1, 1, false, false, out r, out g, out b);
                Check(r == g && g == b, "limited-range shadow keyed on expanded luma decodes neutral", r + "," + g + "," + b);
                VideoPlaneCapture.InputLimited = limPrev;
                Check(VideoPlaneCapture.ShadowChromaWeight(18) == 0.0 && VideoPlaneCapture.ShadowChromaWeight(40) == 1.0
                      && VideoPlaneCapture.ShadowChromaWeight(29) > 0.4 && VideoPlaneCapture.ShadowChromaWeight(29) < 0.6,
                      "weight endpoints and midpoint", VideoPlaneCapture.ShadowChromaWeight(29).ToString("0.###"));
            }
            Console.WriteLine();

            Console.WriteLine("PASSED " + _pass + "   FAILED " + _fail);
            Console.WriteLine("==================================================");
            return _fail == 0 ? 0 : 1;
        }

        static void TestEmptyPlane()
        {
            Console.WriteLine();
            Console.WriteLine("[11] empty video-plane detection (IsEmptyPlane)");
            int n = VideoPlaneCapture.CBytes;

            var empty = new byte[n];                       // unfilled buffer while the panel wakes
            Check(VideoPlaneCapture.IsEmptyPlane(empty), "all-zero chroma plane is empty", "");

            var grey = new byte[n];                        // neutral grey: U = V = 128
            for (int i = 0; i < n; i++) grey[i] = 128;
            Check(!VideoPlaneCapture.IsEmptyPlane(grey), "neutral grey is not empty", "U=V=128");

            var yellow = new byte[n];                      // saturated yellow (BT.709): U ~16, V ~138
            for (int i = 0; i < n; i += 2) { yellow[i] = 16; yellow[i + 1] = 138; }
            Check(!VideoPlaneCapture.IsEmptyPlane(yellow), "saturated yellow is not empty", "U=16 V=138");
        }

        static void TestScreenEdges()
        {
            Console.WriteLine("[10] configurable screen edges and open-strip topology");
            string[] names = { "top", "right", "bottom", "left" };
            foreach (int total in new[] { 4, 5, 73, 120, 490 })
            {
                for (int mask = 0; mask < 16; mask++)
                {
                    var layout = new ZoneLayout(960, 540, total, 0.08, (ScreenEdges)mask);
                    bool ok = layout.Total == (mask == 0 ? 0 : total)
                        && layout.Zones.Length == layout.Total;
                    int[] counts = { layout.TopCount, layout.RightCount, layout.BottomCount, layout.LeftCount };
                    int sum = 0;
                    for (int edge = 0; edge < 4; edge++)
                    {
                        sum += counts[edge];
                        ok &= ((mask & (1 << edge)) == 0) ? counts[edge] == 0 : counts[edge] > 0;
                    }
                    ok &= sum == layout.Total;
                    for (int i = 0; i < layout.Total; i++)
                    {
                        Zone z = layout.Zones[i];
                        int edge = Array.IndexOf(names, z.Edge);
                        ok &= (mask & (1 << edge)) != 0;
                        ok &= z.X0 >= 0 && z.X1 <= 960 && z.X0 < z.X1
                            && z.Y0 >= 0 && z.Y1 <= 540 && z.Y0 < z.Y1;
                        int next = layout.Next[i], prev = layout.Previous[i];
                        int circularNext = (i + 1) % layout.Total;
                        bool joined = z.Edge == layout.Zones[circularNext].Edge
                            ? circularNext != 0 : names[(edge + 1) % 4] == layout.Zones[circularNext].Edge;
                        ok &= next == (joined ? circularNext : i);
                        ok &= next == i || layout.Previous[next] == i;
                        ok &= prev == i || layout.Next[prev] == i;
                    }
                    foreach (int requested in new[] { 4, 24, 73 })
                    {
                        int[] samples = layout.SampleZones(requested);
                        ok &= samples.Length == Math.Min(layout.Total, requested);
                        var seen = new HashSet<int>(samples);
                        ok &= seen.Count == samples.Length;
                        for (int i = 0; i < samples.Length; i++)
                            ok &= samples[i] >= 0 && samples[i] < layout.Total && (i == 0 || samples[i] > samples[i - 1]);
                        for (int i = 0; i < layout.Total; i++)
                            if (layout.Previous[i] == i || layout.Next[i] == i) ok &= seen.Contains(i);
                        var raw = new int[samples.Length * 3];
                        for (int i = 0; i < raw.Length; i++) raw[i] = 512;
                        var colors = new ZoneColors(layout.Total);
                        layout.InterpolateSamples(samples, raw, samples.Length, colors.R, colors.G, colors.B);
                        for (int i = 0; i < layout.Total; i++)
                            ok &= colors.R[i] == 128 && colors.G[i] == 128 && colors.B[i] == 128;
                    }
                    Check(ok, "edge subsets: zones, bounds, connections, PPI coverage", "zones=" + total + " mask=" + mask);
                }
            }

            var bottom = new ZoneLayout(80, 40, 8, 0.10, ScreenEdges.Bottom);
            var image = SolidImage(80, 40, 0, 255, 0);
            for (int y = 36; y < 40; y++)
                for (int x = 0; x < 80; x++) SetPixel(image, x, y, (byte)(x < 40 ? 255 : 0), 0, (byte)(x < 40 ? 0 : 255));
            ZoneColors extracted = bottom.Extract(image);
            Check(extracted.B[0] == 255 && extracted.R[7] == 255 && extracted.G[0] == 0
                  && bottom.BottomCount == 8 && bottom.Zones[0].X1 == 80 && bottom.Zones[7].X0 == 0,
                  "bottom-only samples the entire lower band in right-to-left order", "");
            var blur = new ZoneColors(8);
            blur.R[0] = 200; blur.B[7] = 200;
            Colors.SpatialRing(blur, 0.5, bottom);
            Check(blur.B[0] == 0 && blur.R[7] == 0 && blur.R[0] == 150 && blur.B[7] == 150,
                  "bottom blur holds open endpoints without wraparound", "");
            var interp = new ZoneColors(8);
            bottom.InterpolateSamples(new[] { 2, 5 }, new[] { 1020, 0, 0, 0, 0, 1020 }, 2, interp.R, interp.G, interp.B);
            Check(interp.R[0] == 255 && interp.B[0] == 0 && interp.B[7] == 255 && interp.R[7] == 0
                  && interp.R[3] == 170 && interp.B[3] == 85,
                  "PPI interpolation holds endpoints and interpolates the interior", "");

            var opposite = new ZoneLayout(80, 40, 8, 0.1, ScreenEdges.Top | ScreenEdges.Bottom);
            var separate = new ZoneColors(8);
            opposite.InterpolateSamples(new[] { 1 }, new[] { 1020, 0, 0 }, 1, separate.R, separate.G, separate.B);
            bool isolated = true;
            for (int i = 0; i < 8; i++) isolated &= separate.R[i] == (i < opposite.TopCount ? 255 : 0);
            separate.R[opposite.TopCount - 1] = 255;
            Colors.SpatialRing(separate, 1, opposite);
            isolated &= separate.R[opposite.TopCount] == 0 && separate.R[7] == 0;
            Check(isolated, "disconnected edges never share PPI samples or blur", "unmeasured run stays black");

            var corner = new ZoneLayout(80, 40, 8, 0.1, ScreenEdges.Top | ScreenEdges.Left);
            Check(corner.Next[7] == 0 && corner.Previous[0] == 7
                  && corner.Next[corner.TopCount - 1] == corner.TopCount - 1,
                  "adjacent left/top edges connect across the zone-array seam", "");
            var cornerColors = new ZoneColors(8);
            corner.InterpolateSamples(new[] { 0, 6 }, new[] { 0, 0, 1020, 1020, 0, 0 }, 2,
                                      cornerColors.R, cornerColors.G, cornerColors.B);
            Check(cornerColors.R[7] == 127 && cornerColors.B[7] == 127,
                  "PPI interpolates through a real left/top corner", "");

            var ring = new ZoneLayout(80, 40, 8, 0.1);
            var oldBlur = new ZoneColors(8); var newBlur = new ZoneColors(8);
            oldBlur.R[0] = newBlur.R[0] = 200;
            Colors.SpatialRing(oldBlur, 0.5);
            Colors.SpatialRing(newBlur, 0.5, ring);
            Check(newBlur.R[7] == 50 && Colors.MeanDelta(oldBlur, newBlur) == 0,
                  "full-edge blur retains the existing closed ring", "");
            var ringColors = new ZoneColors(8);
            ring.InterpolateSamples(new[] { 0, 4 }, new[] { 1020, 0, 0, 0, 0, 1020 }, 2,
                                    ringColors.R, ringColors.G, ringColors.B);
            Check(ringColors.R[7] == 191 && ringColors.B[7] == 63 && ringColors.R[4] == 0 && ringColors.B[4] == 255,
                  "full-edge PPI interpolation wraps as before", "");
            byte[] mapped = WledOutput.BuildDrgbMapped(extracted, 1, 1, 1, 0, 7, true, 8);
            Check(mapped[2] == 255 && mapped[4] == 0 && mapped[23] == 0 && mapped[25] == 255,
                  "bottom strip can map left-to-right with offset N-1 and reverse", "");
            var disabled = new ZoneLayout(80, 40, 8, 0.1, ScreenEdges.None);
            Check(disabled.Extract(image).Count == 0 && disabled.SampleZones(24).Length == 0,
                  "all edges disabled produces no sampling zones", "runtime holds the WLED blackout");
        }

        static bool Throws(Action a)
        {
            try { a(); return false; }
            catch { return true; }
        }

        static PngImage SolidImage(int w, int h, byte r, byte g, byte b)
        {
            var img = new PngImage { Width = w, Height = h, Rgba = new byte[w * h * 4] };
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                    SetPixel(img, x, y, r, g, b);
            return img;
        }

        static void SetPixel(PngImage img, int x, int y, byte r, byte g, byte b)
        {
            int o = (y * img.Width + x) * 4;
            img.Rgba[o] = r; img.Rgba[o + 1] = g; img.Rgba[o + 2] = b; img.Rgba[o + 3] = 255;
        }
    }
}
