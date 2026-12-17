# Changelog

All notable changes. The format follows [Keep a Changelog](https://keepachangelog.com/en/1.1.0/), and
versions follow the TPK manifest version. `Ambilight.Version` (reported in telemetry) is the build
identifier.

## [1.1.0] — 2026-12-17 (build v16)

### Added
- **Full-frame capture on Tizen 8.** On the S90C, `libvideo-capture` answered `rc=-95` because its
  implementation `libvideo-capture-impl-sec.so` failed to load: its `DT_NEEDED` `libtzcapturec.so` is
  `EPERM` for a sideloaded app. That library is used only for protected content; normal capture is plain
  DRM ioctls. The app now ships a 1.6 KB stub of that soname (`res/libtzcapturec.so`, source in
  `TizenAmbilight/native/`) and loads it `RTLD_GLOBAL` before `impl-sec`, only when the system library is
  refused. Measured on a QE77S90C: `rc=0`, 960x540 NV12, ~33 ms per capture. The stub fails every call,
  so protected content still falls back to the sampler. Telemetry `tv` reports `preload=`.
- **Tizen 6.0 (2021) library paths.** `impl-sec` is also looked up by soname and under `/usr/lib`, and
  `preload=` lists the capture libraries found. Contributed by @rikels (build v11).
- **`hdr` in the Apps2Samsung install form.** An optional field takes `0` (SDR TV), `1` (default, always
  full-range PQ) or `2` (follow the TV's content type and HDMI black level; verified only on Tizen 8).
  Leaving it blank keeps `1`: `config.example.json` now carries `"hdr": 1` and
  `tools/check-apps2samsung.py` checks the field's pattern, its patch and that default.
- **Decoder regression case for a 2020 Q60T** (issue #27, Tizen 5.5, an SDR Apple TV clip captured as
  full-range BT.2020/PQ). Harness section [14] runs the reporter's measured red, green, blue and white plane
  means through the default `hdr=1` decode: red 251/18/0 (reporter's host build: 255/22/0), dominant green
  and blue, neutral white. 191 harness checks (build v16).

### Changed
- **SDR/HDR and signal range can follow the TV (`hdr=2`, opt-in).** The decoder assumed full-range PQ for
  everything, but the plane's encoding depends on the source: on an S90C the PC's HDMI input carried
  full-range PQ, the Jellyfin app limited-range BT.709 for SDR files and limited-range PQ for HDR10. SDR in
  apps came out too bright with shifted hues (pure green became #00ff91). With `hdr=2` the app reads the
  TV's own content type and HDMI black level from its AV output control service (`libavoc.so`) on a
  separate thread, and falls back to a luma-histogram guess on firmware without it. The default stays
  `hdr=1` (always full-range PQ); AVOC is only verified on Tizen 8, so the poller starts only when `hdr=2`
  is selected and the default path never calls avocd. `hdr` values other than 0, 1 and 2 still mean PQ.
  New `range` setting and token (`0` = automatic). Telemetry gains `signal` and `avoc`; harness sections
  [12] and [13] (build v13). The shadow chroma fade is keyed on the range-expanded luma. (build v15)
- **Changed meaning of `hdr=0`.** The SDR path now uses the BT.709 matrix instead of BT.601. It still
  assumes limited range unless `range=1`.
- **HLG** (`hdr=2` only) is decoded on that SDR path, with no BT.2020 -> 709 conversion.
- **README: 2020 TVs on Tizen 5.5.** The compatibility table now records the three reports: a TU7000
  (#15), a Q60T (#27) and a HyperTizen-based build on a Q80T (#12). Capture works only with a local build
  retargeted to Tizen 5.5 (`api-version` 5.5, `tizen60`), not with the release TPK (`tizen90`).

### Fixed
- **Sampler strip pumped on near-static pictures.** The stale-frame fade exists because the video plane
  keeps a closed video's last frame; the sampler measures the picture as shown, so a static picture is
  real. Its point spots read "frozen" whenever the edges were calm, so the strip dimmed after `staleMs`
  and snapped back each time one spot moved (seen on Samsung's HDMI animation). The fade now applies to
  the video plane and file backends only.
- **HDR lost about two thirds of its saturation.** The HDR decode scaled R'G'B' by one luma factor in the
  PQ code domain and then treated the result as gamma-2.4 encoded. A saturated colour's PQ codes sit close
  together, so on an S90C (PC HDMI input, HDR desktop) pure red reached the strip as 135/66/42 and blue as
  54/34/93. Each channel now goes through the PQ EOTF, BT.2020 -> 709 in linear light, hue-preserving scale
  above reference white, gamma 2.4 out, so greys do not move: red 248/35/11, blue 59/31/255 on the same patches. The tone curve
  stays luma-only. Token `hdrlin=0` restores the old path. Telemetry gains `plane_yuv` (raw zone-mean
  Y/U/V, for fitting against test patches); harness section [11] checks measured patches and that red and
  blue keep their saturation. (build v12)
- **Shadow chroma fade left a green cast in HDR and faded real colour.** The fade scaled chroma by its
  weight, so a dark HDR shadow with the plane's 1-3 code chroma bias still decoded 15/17/17 through the
  linear decode, and saturated colours at low luma (BT.709 blue, Y=32) lost a third of their chroma. The
  fade now shrinks the chroma vector by up to 4 codes (the measured bias), tapering to nothing for chroma
  above 16 codes: the same shadow decodes 16/16/16, saturated blue is unchanged, and nothing above the
  band changes. (build v14) The cast is removed only near the bottom of the band (Y up to about 24); in
  the middle it is reduced, not removed (Y=30: 18/22/22, against 13/23/23 with the fade off), and from
  Y=40 up the fade does nothing, as before.

## [1.0.2] — 2026-11-21 (build v8)

### Removed
- Removed the unused JPEG capture path and its decoder (PNG is the only format requested; the +0x0c
  request field keeps its legacy value 90).

### Added
- **Tizen 8 sampler.** Tizen 8 firmware exports the RGB-measure API as `ve_*` instead of `ppi_ve_*`, so
  the sampler found nothing and the app had no source on those TVs. It now tries `ppi_ve`, `ve` and
  `cs_ve` and uses the first complete family (reported as `ppi.family` in telemetry). Verified on a 2023
  S90C (Tizen 8.0), where full-frame capture is blocked even with a partner certificate and the sampler
  is the only source.
- Independent `edgeTop`, `edgeRight`, `edgeBottom` and `edgeLeft` settings for partial LED strips.
  Enabled edges share all zones; all disabled holds the strip black. The plane, file and PPI paths
  share the layout. Spatial blur and PPI interpolation respect missing edges, while the default
  four-edge layout is unchanged.
- Apps2Samsung catalog template: optional 0/1 fields for each screen edge, with all
  edges enabled when omitted; the catalog checker covers all 16 combinations.

### Fixed
- **Sampler smoothed every scene cut.** The rolling sampler re-measures only a couple of spots per frame,
  so the frame-wide mean delta never crossed `alphaCut` and the fast alpha never engaged. On sampler
  frames the slow/fast choice is now made per zone, so each spot snaps to a cut when it is re-measured.
  The video-plane path is unchanged.
- Docs: signing needs a **partner**-level certificate. A public certificate installs and starts the app,
  but Tizen blocks the capture libraries (`Operation not permitted`). Reported in #1; the docs
  previously said public was enough.
- Compatibility table: 2021 / Tizen 6.0 report (#2).
- README: TizenAmbilight is now listed in the Apps2Samsung community catalog; install steps
  updated (was "catalog entry pending").

### Verified
- The S84F runs on Samsung's Tizen 10 firmware update: video-plane capture at ~19.5 fps with zero
  failures. The update deletes sideloaded apps, so reinstall after a firmware update.

## [1.0.0] — 2026-10-22 (build v6)

### Added (v6)
- **DRM fallback.** When the video plane returns `rc=-4` (copy protection) three times in a row, the app
  switches to the TV's own RGB-measure block (`libvideoenhance` `ppi_ve_*`, the interface Samsung's Hue
  Sync support uses) and hands back to the plane on the first `rc=0`. It reads spot colours, never a frame
  of protected video. Measured limits on the one tested TV (S84F, Tizen 9): 2 measure slots, about
  100-116 readings per second, per-spot refresh 12-15 Hz at 8 spots, 8-10 Hz at 12, 4-5 Hz at 24
  (default), about 1.4 Hz at 73 (measured at a 17 ms settle; the shipped default is the TV-reported 20 ms,
  which measured 80-99 readings/s and 3.3-4.1 Hz per spot at 24 spots). The ~25 fps the strip is rendered at is interpolation between those
  updates, not new measurements. Letterbox bars are detected and cropped (`ppibars`). Hand-back to the
  plane is implemented and was seen to trigger once on a pre-release build (a static-scene `rc=0` while a
  streaming app was on screen); the real end of protected playback has **not** been observed; colour fidelity against the plane is
  **unmeasured**. See `docs/how-it-works.md#drm-fallback`.
- Settings `ppiZones` (default 24) and `ppiSettleMs` (default: the TV-reported value); `ppiZones` is also an
  optional field in the Apps2Samsung catalog entry. Control tokens `backend=2`, `pz`, `psleep`, `ppibars`
  and the read-only diagnostics `ppigrid`, `pfresh`. Telemetry gains `backend_active`, `ppi_*` counters and
  a `ppi` block.
- README: an Install section that says plainly why no pre-signed `.tpk` exists (the signing certificate
  embeds one TV's DUID), a Compatibility section (tested on the S84F / Tizen 9 only, what the TV must
  provide, how to check from the log and telemetry) and a "DRM content" section.

### Changed (v6)
- The fallback's slot count and settle time come from `ppi_ve_get_rgb_measure_condition` (clamped), never
  from constants measured on one TV. If `libvideoenhance.so` or a symbol is missing, or the condition is
  implausible, the app stays on the plane, logs why, and makes no further `ppi_ve` call.
- A config with no `wledIp` now reports `IDLE: no wledIp configured` in telemetry (it previously claimed
  datagrams were being sent).
- The release workflow's artifact is named `...-default-cert.tpk` and its notes say it is a default-signed
  build for re-signing, not an installable package.

## v5 (MR !3)

### Added
- `config.json` settings file, bundled into the TPK (`res/config.json`). Copy
  `config.example.json`, edit it, and build. Precedence: app preference > `config.json` > default.
- Apps2Samsung catalog entry (`packaging/apps2samsung/`). Its install form fills in the WLED IP, LED
  count and strip mapping, so no build is needed.
- `peak` is now a settings key (it was token-only), and there is a new `barRows` / `brows` switch for
  letterbox row detection.
- CI on GitLab and GitHub. Tagged releases publish the TPK plus `SHA256SUMS` as a GitHub Release.
- Host tests for zone→LED mapping, the config parser and power-state parsing (79 checks).
- Documentation: a new README, `docs/` (how it works, configuration, development), CONTRIBUTING,
  issue templates.

### Changed
- **Breaking:** the package id is now `dev.ritwickverma.TizenAmbilight` (was
  `io.gh.hermes.TizenAmbilight`). Uninstall the old app first.
- **Breaking:** no built-in WLED, telemetry or control addresses. A fresh install sends nothing until
  `wledIp` is set, and empty endpoints are skipped quietly instead of erroring.
- `ledCount` and `zoneCount` default to each other, and both are capped at 490 (the DRGB limit; was 512).
  `mapOffset` now defaults to 0.
- Letterbox **row** detection is off by default. Pillarbox column detection stays on.
- `Program.cs` is split into focused partial-class files. There is no logic change from the split.

### Fixed
- Startup required the *legacy* capture library even when the default video-plane backend was
  selected and ready. On firmware without `libdisplay-capture-api` the app would have idled forever.
- `ConfigFile.Load` now resets earlier values (found by the new tests).

## v4 — 2026-10

First public source release: video-plane capture, HDR/gamut colour pipeline, adaptive tone curve,
WLED DRGB output, control channel and telemetry. Verified on a 2025 Samsung S84F (Tizen 9).
