# TizenAmbilight

[![pipeline](https://gitlab.com/ritwick7/TizenAmbilight/badges/master/pipeline.svg)](https://gitlab.com/ritwick7/TizenAmbilight/-/pipelines)
[![license: MIT](https://img.shields.io/badge/license-MIT-blue)](LICENSE)
[![site](https://img.shields.io/badge/site-ritwickverma.dev-ff6f00)](https://www.ritwickverma.dev/)
[![tip](https://img.shields.io/badge/tip-buy_covfefe_for_Ritwick-e91e63)](https://buycovfefefor.ritwickverma.dev/)

**A real-frame ambilight for Samsung Tizen TVs.** One small headless app runs *on the TV*, reads the
decoded video picture straight out of memory, and drives a [WLED](https://kno.wled.ge/) LED strip over
your Wi-Fi.

[![TizenAmbilight running on a Samsung S84F: the LED glow behind the TV follows the colours of the picture](docs/media/showcase-preview.webp)](docs/media/showcase.mp4)

*A 10-second loop from a phone recording on a 2025 Samsung S84F, using the full-picture capture path at
about 20 fps. [Watch the full 32-second video](docs/media/showcase.mp4) (1080p, converted from the
phone's HDR recording to standard dynamic range, audio removed).*

* **No extra hardware.** No capture card, HDMI splitter or Raspberry Pi; just the TV and a WLED strip.
* **No middleware.** No Hyperion or HyperHDR server in between. One process goes from capture to colour
  maths to UDP, at about 25 fps.
* **The whole picture.** It averages the full 960×540 video plane into perimeter zones, rather than a
  handful of sample points.
* **HDR-aware.** It decodes PQ (HDR10) properly, maps BT.2020 colours into what LEDs can show, and adapts
  the tone curve to the scene.
* **Keeps going under DRM, coarsely.** Streaming apps withhold the video plane. The app then switches to
  the TV's own built-in colour measurement (the one Samsung's Hue Sync support uses): a handful of spot
  colours instead of the whole picture, and far slower. See [DRM content](#drm-content).

> [!WARNING]
> **Status: early, and tested on one TV.** It was developed on a 2025 Samsung S84F (Tizen 9, now also verified on Tizen 10). It relies
> on an undocumented Samsung library that may be missing or different on other models and firmware.
> If you try it on another TV, please [report what happened](#device-reports), whether it worked or not.

---

## Contents

- [Compatibility](#compatibility)
- [DRM content](#drm-content)
- [What you need](#what-you-need)
- [Install](#install)
- [Configuration](#configuration)
- [Updating safely](#updating-safely)
- [Troubleshooting](#troubleshooting)
- [FAQ](#faq)
- [How it works](#how-it-works)
- [Contributing and device reports](#contributing)
- [Security](#security) · [Credits](#credits) · [License](#license)

## Compatibility

**Tested on exactly one TV: a 2025 Samsung S84F, on Tizen 9.0 and, after Samsung's firmware update, Tizen 10.0.** Everything below that says "works" means
that TV. Other models are untested, not known to fail.

| Model year | Tizen | Status |
|---|---|---|
| 2025 | 9.0 | ✅ Works on the S84F (OLED, `QN77S84FAEXZA`). Other Tizen 9 models are likely to work but unconfirmed; one Q7F user reports capture is blocked unless the app is signed with a partner certificate ([#1](https://github.com/RitwickVerma/TizenAmbilight/issues/1)). |
| 2025 on 10.0 firmware | 10.0 | ✅ Works on the same S84F after its Tizen 10 update: video-plane capture at ~19.5 fps, zero capture failures. The firmware update deletes sideloaded apps, so reinstall after updating. |
| 2026 | 10.0 | ⚠️ One report: an **S85H** ([#26](https://github.com/RitwickVerma/TizenAmbilight/issues/26)) runs the 1.1.0 release TPK installed through Apps2Samsung, with `hdr` set by hand in its `res/config.json`, and the strip follows the picture with low latency. SDR video needs `hdr` 0: the default `hdr` 1 decodes it as HDR, so reds look pink and greens teal. Other models untested. |
| 2022–2024 | 6.5–8.0 | ⚠️ One report: a 2023 S90C (`QE77S90CATXXH`, Tizen 8.0, partner certificate) runs the `tizen90` build, Full-frame capture works through the bundled `libtzcapturec` stub (see [development](docs/development.md#tizen-8-capture-stub)); the hardware sampler covers DRM-protected video. Earlier builds had the sampler only (12 spots, release 1.0.2 / build v7 or later). A 2023 Crystal UHD (`TU65CU8005KXXC`, partner certificate, [#5](https://github.com/RitwickVerma/TizenAmbilight/issues/5), [#8](https://github.com/RitwickVerma/TizenAmbilight/issues/8)) captures the video plane at ~12.5 fps, but its hardware sampler does not start (`ppi_ve_get_rgb_measure_condition rc=-1`, 0 slots), so the strip goes dark during DRM playback. Other models untested. |
| 2021 | 6.0 | ⚠️ Works on three sets, each with a **local build retargeted** to `tizen80` or `tizen60` and a partner certificate (the QN90A would not start a `tizen90` build). The TV's own `libtzcapturec.so` is blocked (`Operation not permitted`), so capture needs the bundled `libtzcapturec` stub (in the app since 1.1.0). **Q70A** (`GQ75Q70AATXZG`, [#2](https://github.com/RitwickVerma/TizenAmbilight/issues/2)): ~25 fps from built-in apps, ~17 fps over HDMI; the TV's own Netflix/Prime/Disney+ stay dark (`rc=-4`, no hardware sampler on 6.0), while a Fire TV Stick over HDMI is captured; the TV reports SDR/HDR, so `hdr` 2 gets the colours right ([#19](https://github.com/RitwickVerma/TizenAmbilight/issues/19)). **QN800A** (`QE65QN800ATXXN`, [#2](https://github.com/RitwickVerma/TizenAmbilight/issues/2)): 960x540 capture in ~75 ms; DRM content untested. **AU7172** (`UE50AU7172UXXH`, [#28](https://github.com/RitwickVerma/TizenAmbilight/issues/28)): `tizen60` build, WLED receives ~27 fps; SDR video needs `hdr` 0 and `range` 1. **QN90A** (`GQ55QN90AATXZG`, [#2](https://github.com/RitwickVerma/TizenAmbilight/issues/2)): partner certificate confirmed, `rc=-95` before the stub existed; not retested with it yet, on the same firmware as the Q70A. |
| 2020 | 5.5 | ⚠️ Three reports. The video plane is captured only with a **local build retargeted to Tizen 5.5** (`api-version` 5.5, `tizen60` target) and a partner certificate, not with the release TPK (`tizen90`), which a TU7000 refuses with install error [118,-4]. **TU7000** (`UA55TU7000`, [#15](https://github.com/RitwickVerma/TizenAmbilight/issues/15)): full-frame capture at ~60 fps (`targetFps` 60) from HDMI sources and the TV's own Netflix/YouTube; the plane is SDR (`hdr` 0), 720x540 packed, with letterbox bars in it (`barRows` 1), and needs the 0x0 plane-size fix. **Q60T** (`QE55Q60TAUXXH`, [#27](https://github.com/RitwickVerma/TizenAmbilight/issues/27)): the strip works from an Apple TV over HDMI, and an SDR clip arrives as full-range BT.2020/PQ, which the default `hdr` 1 decodes (tested on a local 5.5 build, not yet on a release). **Q80T** (`QE55Q80TCTXZG`, [#12](https://github.com/RitwickVerma/TizenAmbilight/issues/12), a HyperTizen-based build, not this app): capture works from HDMI with the 7.x-and-below capture struct layout, and DRM content returns `-4`. |
| 2019 and older | ≤ 5.0 | ❌ Unknown, probably not without porting work. Untested. |

What the app needs from the TV:

| need | used for | if missing |
|---|---|---|
| A Tizen .NET runtime that can load a `tizen90` app (the manifest asks for API level 6.5, the project targets `tizen90`) | running at all | the app does not install or start |
| `libvideo-capture.so` exporting `secvideo_api_capture_video_main` | the video plane (the normal source) | the app idles and retries every 60 s; nothing is sent to the strip |
| `libvideoenhance.so` exporting `ppi_ve_get_rgb_measure_condition`, `ppi_ve_set_rgb_measure_position`, `ppi_ve_get_rgb_measure_pixel` | the DRM fallback only | the fallback never engages; the app stays on the plane and the strip goes dark under DRM, as before |

**How to check on your TV** (needs `probeEndpoint` set, see
[diagnostics](docs/development.md#diagnostics-telemetry-and-frame-dumps)):

* `tv` in any telemetry report ends in `captureApi=ok` or `captureApi=UNAVAILABLE`, and the startup log
  has `video-plane backend ready: ...` or `VIDEO-PLANE backend NOT ready: <why>`. If it is not ready, the
  app cannot work on that TV.
* The DRM fallback is only tried when a streaming app withholds the plane. The log then says either
  `ppi sampler ready: cond rc=0 slots=N block=WxH settle=Tms ...` or `ppi sampler NOT ready: <why>`. To
  check without waiting for DRM content, send `backend=2` on the [control channel](docs/configuration.md#live-control-channel)
  and read the `ppi` block in telemetry (`ready`, `init_error`, `cond_slots`, `cond_sleep_ms`); send
  `backend=0` to go back. The slot count and settle time come from what your TV reports, never from the
  numbers measured on the S84F.

Reports from other TVs are the most useful thing you can send; see [device reports](#device-reports).

## DRM content

Streaming apps mark their picture as copy-protected, and the TV then refuses the video-plane capture
(`rc=-4`). **The protected picture is never captured or copied.** Instead, after three refusals in a
row, the app switches to the TV's own colour-measurement block (`libvideoenhance` `ppi_ve_*`), the
interface Samsung's Hue Sync support is built on. It reads a few average colours, inside the video
processor, and never receives a frame. The strip keeps following the picture, but it is a different and
much weaker source:

* **Only 2 measurement slots**, so at most about **100 readings per second** at the TV's own settle time
  (20 ms), or about 116 at 17 ms, the shortest wait that was still fresh on the S84F. The default is the
  TV-reported 20 ms; on the S84F that measured **80-99 readings per second** in the final build.
* **Spots, not the picture.** `ppiZones` (default 24) spots are measured round the screen edge and
  interpolated onto the other zones. Per-spot refresh on the S84F (measured at a 17 ms settle): 8 spots ≈
  12-15 Hz, 12 ≈ 8-10 Hz, **24 ≈ 4-5 Hz**, 73 ≈ 1.4 Hz. At the default 20 ms settle the default 24 spots
  measured **3.3-4.1 Hz**. The app still renders about 24 frames per second, but that is
  *interpolation* between those updates, not new measurements. Do not read it as a frame rate.
* **Letterbox bars are visible to it** (the plane hides them), so the app detects them and moves the
  spots into the picture (`ppibars`).
* Colours are the TV's 10-bit measurement reduced to 8 bits, with no HDR decode. How close that is to the
  plane's colours has **not** been measured.
* Hand-back to the plane is implemented (the plane is polled twice a second) and was seen to trigger once
  on a pre-release build: in a static scene the plane returned `rc=0` while a streaming app was still on
  screen, the strip went back to the plane, and about 20 s later back to the fallback after three more
  `rc=-4`. So expect occasional flips between the two sources. The case that matters, protected playback
  actually ending, has **not** been observed.

Details and the measurement method are in [docs/how-it-works.md](docs/how-it-works.md#drm-fallback).

## What you need

* A Samsung Tizen TV with **Developer Mode** enabled. Open **Apps**, type `1 2 3 4 5` on the remote,
  switch Developer Mode on and enter your computer's IP, then unplug the TV for about 60 s.
* A **WLED** controller (ESP32/ESP8266) driving an LED strip around the TV, on the same network.
  Up to 490 LEDs.
* **Recommended in WLED:** give the controller a fixed IP (a DHCP reservation), and enable
  *Settings → Sync Interfaces → Realtime → "Force max brightness"* (or set the brightness to 255). WLED's master
  brightness also scales realtime data, so a controller at the default of 128 shows the ambilight at
  50%.

## Install

> [!IMPORTANT]
> **There is no downloadable, ready-to-install `.tpk`, and there cannot be one.** Samsung TVs only install
> packages signed with a certificate that embeds *that TV's* unique ID (DUID). A `.tpk` signed for the
> author's TV installs on no other TV. The `.tpk` attached to each
> [release](https://github.com/RitwickVerma/TizenAmbilight/releases) is built with the Tizen SDK's
> default certificate, which a retail TV rejects; it exists only as input for Apps2Samsung to re-sign.
> Pick one of the two routes below.

### Option 1 (recommended): Apps2Samsung, no build

TizenAmbilight is listed in the Apps2Samsung
[community catalog](https://github.com/Apps2Samsung/tizen-community-packages) (category **Tools**).
[Apps2Samsung](https://github.com/Apps2Samsung/Apps2Samsung) downloads the latest
[release](https://github.com/RitwickVerma/TizenAmbilight/releases), signs it for your TV and installs it.

1. Enable Developer Mode on the TV (see [What you need](#what-you-need)) and connect Apps2Samsung to it.
2. Make sure your Samsung certificate is **partner** level (see the note below).
3. Find **TizenAmbilight** in the catalog and install it. The install form asks for:

| field | example |
|---|---|
| WLED IP address | `192.168.1.50` |
| Number of LEDs | `96` |
| Where the strip's first LED sits, counted clockwise from the screen's top-left corner | `0` |
| Strip runs counter-clockwise? | `0` |
| *(optional)* Spots measured under DRM content (`ppiZones`, 4-73) | `24` |
| *(optional)* Colour mode (`hdr`): `0` = SDR TV, `1` = always full-range HDR/PQ, `2` = follow the TV's content type and HDMI black level (verified only on Tizen 8) | `1`; blank = `1` |
| *(optional, with the updated catalog entry)* Top / right / bottom / left edge enabled | `1` = enabled, `0` = disabled; blank = enabled |

4. Power-cycle the TV (see [Starting it](#starting-it)).

Not sure about the mapping answers? Use `0` and `0`, then see [Getting the LED mapping right](docs/configuration.md#getting-the-led-mapping-right).
Leave the optional fields alone unless you know you want them. To change an answer later, install again
with the new values (read [Updating safely](#updating-safely) first).

> [!IMPORTANT]
> **Sign with a partner-level certificate.** Apps2Samsung signs at the *public* level unless you choose
> partner when it creates your certificate; an existing public certificate has to be re-created as
> partner. With a public certificate the app runs but Tizen blocks the capture libraries, so the strip
> stays dark (startup log: `Operation not permitted`). An install through Apps2Samsung with its partner
> option has not been confirmed working yet: please [report](#device-reports) either way.

### Option 2: build from source and sign it yourself

You need your own Samsung certificate profile **for your own TV's DUID**, at the **partner** privilege
level (Tizen Studio's Certificate Manager creates it with the TV connected); that is why nobody else's
signed package will work for you. A public-level certificate installs, but capture is blocked.

```bash
git clone https://github.com/RitwickVerma/TizenAmbilight.git && cd TizenAmbilight
cp TizenAmbilight/config.example.json TizenAmbilight/config.json      # set wledIp, ledCount, ...
dotnet msbuild TizenAmbilight/TizenAmbilight.csproj -restore -t:Rebuild -p:Configuration=Release
```

Then re-sign the TPK with your profile and install it with the Tizen CLI. The steps are in
[docs/development.md](docs/development.md#sign-and-install-with-your-own-certificate).

### If you only set `wledIp`

Nothing else is required. With **no** settings at all the app starts, computes colours and sends nothing
anywhere (its log and telemetry say `no wledIp configured`). With only `wledIp` (and `ledCount`) set it
drives the strip; the telemetry collector (`probeEndpoint`) and the control channel (`controlUrl`) are
optional helpers, off unless you set them.

### Starting it

TizenAmbilight is a background service with no icon or screen. It is set to start when the TV boots
(`on-boot`), so after installing, **power-cycle the TV** (unplug it, or hold the power button). Some
other sideloaded projects report that `on-boot` is ignored on their firmware. If the strip stays dark
after a cold boot, see [Troubleshooting](#troubleshooting).

## Configuration

For a strip on only some edges (including bottom only), configure `edgeTop`,
`edgeRight`, `edgeBottom` and `edgeLeft` in `config.json`. All default to enabled.
See [choosing the installed edges](docs/configuration.md#choosing-the-installed-edges).


Settings live in `config.json`, which is bundled into the app when it is built or installed. The
essentials:

```json
{
  "wledIp": "192.168.1.50",
  "ledCount": 96,
  "mapOffset": 0,
  "mapReverse": 0
}
```

Everything else (brightness curve, smoothing, HDR handling, bar detection, the DRM fallback's
`ppiZones`, ...) has a tuned default.
[docs/configuration.md](docs/configuration.md) lists every setting. It also covers the optional
**live control channel**, which lets you tune settings and line the strip up while you watch, without
reinstalling.

## Updating safely

> [!CAUTION]
> Installing over a running copy kills it instantly. If that happens in the middle of a capture call,
> the TV's video scaler can get stuck. The strip then stays dark until the TV is **unplugged for a
> minute**. Nothing is damaged, but it is confusing.

* If you run the [control channel](docs/configuration.md#live-control-channel), send `pause` before
  installing and `run` afterwards. A paused app makes no capture calls, so the install is safe.
* Otherwise: install, then unplug the TV for 60 s and plug it back in. That clears a stuck scaler and
  starts the new version.
* Upgrading from a build older than v5 (package id `io.gh.hermes.TizenAmbilight`)? The package id has
  changed, so uninstall the old app first. Otherwise two copies fight over the strip.

## Troubleshooting

| symptom | likely cause and fix |
|---|---|
| Startup log says `Operation not permitted` loading a capture library | The package was signed with a **public** certificate. Re-sign with a **partner** certificate ([how](docs/development.md#sign-and-install-with-your-own-certificate)). |
| Strip never lights up | `wledIp` not set, or not reachable from the TV. Check that WLED shows *"Live"* / a realtime source. Power-cycle the TV once after installing. |
| Strip was working, now stays dark after an update | A stuck scaler (capture `rc=-2`). Unplug the TV for 60 s. |
| Strip is coarse and slow during some apps | DRM-protected content (`rc=-4`). The app has switched to the TV's colour-measurement fallback: a few spots, updated a few times per second. This is a hardware limit, see [DRM content](#drm-content). If it goes fully dark instead, that TV has no `libvideoenhance` measure API: the log says `ppi sampler NOT ready`. |
| Everything is dim | WLED brightness below 255 (it scales realtime data). For a brighter look, raise `gamma`, not `gain`. |
| Colours appear on the wrong side | `mapOffset` / `mapReverse`. Use the test pattern ([guide](docs/configuration.md#getting-the-led-mapping-right)). |
| Flicker between two looks | Something else also streams to WLED (Hyperion, the WLED app, sync). Only one sender can own the strip. |
| Strip glows WLED's own colour (often orange) | The app is not running, so WLED fell back to its own preset after live mode timed out. In standby the app holds the strip black. Set WLED's boot preset to off, and check that the app started. |

For anything else, set `probeEndpoint`, run `tools/stats-receiver.py`, and look at `latest.json`. It
shows the capture status, frame rate, power state and the last log lines
([diagnostics](docs/development.md#diagnostics-telemetry-and-frame-dumps)).

## FAQ

**Why is there no signed `.tpk` to download?**
Samsung only installs packages signed with a certificate that lists *your* TV's unique ID (DUID), so a
TPK signed for one TV installs on no other. Apps2Samsung solves this by signing on your machine for
your TV. Releases therefore attach only a default-certificate build (rejected by retail TVs), which is
input for re-signing, not something to install directly.

**Does it work with HDMI inputs and consoles?**
Untested so far. The video plane carries what the TV decodes for display, so it is plausible, but it
has only been verified with built-in apps. Reports welcome.

**Does it work on Tizen 5 / 2019–2020 TVs?**
Not as built. A 2020 TU7000 on Tizen 5.5 works after retargeting the build to `tizen60` (API 5.5) and
signing with a partner certificate; older TVs are untested. See [Compatibility](#compatibility)

**Does it need the internet or any account?**
No. It talks to your WLED controller and, if you configure them, two optional helpers on your LAN.
Nothing is sent anywhere by default.

**How is this different from HyperTizen or TizenGlow?**
Those sample a few points through a different Samsung library and support many more TVs. This one
reads the whole decoded frame and talks to WLED directly. There is a
[comparison](docs/how-it-works.md#how-this-differs-from-other-tizen-ambilights).

## How it works

```
video plane (960x540, in memory) -> perimeter zones -> HDR decode + gamut map
  -> smoothing + scene-adaptive tone curve -> one WLED DRGB datagram per frame
```

The capture ABI was recovered by static analysis of the TV's own libraries and anchored to return values
measured on the device. [docs/how-it-works.md](docs/how-it-works.md) has the full story: why the video
plane rather than a screenshot, the struct layouts, the colour pipeline, and the safety mechanisms
(standby detection, stale-frame fade, blackout hold).

## Contributing

Issues and merge/pull requests are welcome; see [CONTRIBUTING.md](CONTRIBUTING.md). Development is on
[GitLab](https://gitlab.com/ritwick7/TizenAmbilight), mirrored to
[GitHub](https://github.com/RitwickVerma/TizenAmbilight).

### Device reports

The most useful contribution right now is a report from another TV: model, year, firmware, and what
happened. Open an issue with the **Device report** template. Even "it did nothing" helps.

## Security

Everything here assumes a trusted home network: the WLED protocol, the control channel and the
telemetry endpoint are unauthenticated by design. Read [SECURITY.md](SECURITY.md) before exposing
anything, and use it to report vulnerabilities.

## Credits

The ambilight idea, the DRGB protocol and much hard-won practical detail come from
[Hyperion](https://github.com/hyperion-project/hyperion.ng), [HyperHDR](https://github.com/awawa-dev/HyperHDR)
and [WLED](https://github.com/wled/WLED). The Tizen-side groundwork comes from
[HyperTizen](https://github.com/reisxd/HyperTizen) and [TizenGlow](https://github.com/DuckieOnQuacks/TizenGlow).
[Apps2Samsung](https://github.com/Apps2Samsung/Apps2Samsung) makes sideloading practical.

Built AI-assisted: the code was written with Claude, and the design and every on-device verification
are the author's.

## License

[MIT](LICENSE). Not affiliated with or endorsed by Samsung.
