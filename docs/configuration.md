# Configuration

TizenAmbilight reads its settings from two places:

1. **`config.json`**, bundled into the TPK at build time (or filled in by the Apps2Samsung install
   form). It is read once, at startup.
2. The **live control channel**, an optional URL the app polls every 250 ms. It changes settings while
   the app runs, without a rebuild or reinstall.

Precedence at startup: Tizen app preference (none are set today) > `config.json` > built-in default.
The startup log and every telemetry report record which config file was loaded (`config_source`).

## config.json

Copy `TizenAmbilight/config.example.json` to `TizenAmbilight/config.json`, edit it, and build.
`config.json` is gitignored, so your LAN addresses never reach git. A minimal file looks like this:

```json
{
  "wledIp": "192.168.1.50",
  "ledCount": 96,
  "mapOffset": 40
}
```

Rules:

* The file is one flat JSON object; values are strings, numbers or booleans.
* `true`/`false`, `1`/`0` and `"1"`/`"0"` all work for on/off settings.
* Keys that start with `_` are ignored, so `"_comment": "..."` works as a comment.
* A malformed file is ignored **as a whole** (not half-applied) and reported as `config_source:
  "error: ..."` in the startup log. Every setting then falls back to its default.

### Getting the LED mapping right

Zones run **clockwise from the screen's top-left corner, as seen from the front**. Two settings place
your strip on that ring:

* **`mapOffset`**: where the strip's **first LED** sits, counted in LEDs clockwise from the top-left
  corner. If the strip starts at the top-left corner, it is `0`. If it starts at the bottom-left
  corner of a 23 + 13 + 24 + 13 layout, it is `23 + 13 + 24 = 60`.
* **`mapReverse`**: `1` if the strip runs counter-clockwise (seen from the front) from its first LED.

To check the result, send `test=1` on the control channel. The strip then shows top = red,
right = green, bottom = blue, left = yellow. Adjust `map=` and `rev=` live until the colours line up,
then copy the values into `config.json`.

### Choosing the installed edges

`edgeTop`, `edgeRight`, `edgeBottom` and `edgeLeft` independently enable the edges
that have LEDs. Each defaults to `true` when omitted. Changes take effect after
rebuilding with the updated `config.json` and restarting the app; these settings
have no live control tokens.

For a strip installed only below the TV, merge the following into your config
and set `ledCount` to the number of physical LEDs:

```json
{
  "edgeTop": false,
  "edgeRight": false,
  "edgeBottom": true,
  "edgeLeft": false
}
```

The full `zoneCount` is distributed over enabled edges in proportion to their
lengths, with at least one zone per enabled edge. Disabled edges get no zones.
With bottom only, all zones sample the lower band. Setting all four to `false`
skips capture and holds the strip black (when output is enabled and WLED is configured).

Zones retain clockwise order: top left-to-right, right top-to-bottom, bottom
right-to-left, left bottom-to-top, skipping disabled edges. `mapOffset` now counts
within that reduced sequence. For bottom only, `mapOffset: 0` and `mapReverse: 0`
put LED 0 at the right end as seen from the front. If LED 0 is at the left end,
use `mapOffset` equal to `zoneCount - 1` and `mapReverse: 1`.

Spatial smoothing and PPI interpolation stop at missing edges; they do not blend
the two ends of a bottom-only strip or bridge opposite edges. Adjacent enabled
edges still blend around their shared corner. PPI includes the endpoints of each
open run in its measurement positions, while preserving the configured spot count.
The four-edge layout, sampling and LED mapping remain unchanged by default.
With `test=1`, only installed edges appear in their usual test colours (bottom = blue).

### Apps2Samsung install form

The catalog entry in `packaging/apps2samsung/` exposes each edge as an optional
number field: `1` enables it, `0` disables it, and leaving it blank keeps it enabled.
For bottom only, enter top = `0`, right = `0`, bottom = `1`, left = `0`.
The optional `hdr` field takes `0` (SDR TV), `1` (always full-range PQ) or `2` (follow the TV's
content type and HDMI black level; verified only on Tizen 8). Leaving it blank keeps `1`.
The installer writes these values into `res/config.json` before signing the TPK.

The official Apps2Samsung catalog is maintained separately in
[Apps2Samsung/tizen-community-packages](https://github.com/Apps2Samsung/tizen-community-packages).
Its `packages/RitwickVerma__TizenAmbilight.json` must receive the same fields after
a release containing edge support is available. Editing the copy in this repository
alone does not update the public install form. Installing a standalone local TPK
also does not automatically load the form from this repository.

### All settings

| key | default | meaning |
|---|---|---|
| **Strip** | | |
| `wledIp` | *(empty)* | WLED controller IPv4 address. **Empty means nothing is sent.** |
| `wledPort` | `21324` | WLED UDP realtime port |
| `wledTimeout` | `1` | seconds WLED stays in live mode after the last frame (DRGB timeout byte) |
| `ledCount` | `73` | LEDs on the strip, max 490 (one DRGB datagram). Set this. |
| `zoneCount` | = `ledCount` | screen zones across enabled edges. Fewer than `ledCount` leaves the extra LEDs black. |
| `edgeTop` / `edgeRight` / `edgeBottom` / `edgeLeft` | `true` each | enable installed screen edges; all false holds the strip black |
| `mapOffset` / `mapReverse` | `0` / `0` | where the strip starts and which way it runs (see above) |
| `outputEnabled` | `true` | master switch for UDP output |
| **Colour and tone** | | |
| `hdr` | `1` | `1` = always PQ (HDR); `2` = follow the TV (its AVOC content type: SDR, HDR10, HLG, HDR10+), falling back to a guess from the picture on firmware without AVOC; `0` = always SDR (BT.709). HLG is decoded on the SDR path without BT.2020 -> 709. AVOC is only verified on Tizen 8, so `2` is opt-in. Also in the Apps2Samsung form as an optional field. |
| `range` | `0` | `0` = automatic: with `hdr=2` the TV's effective HDMI black level (Low = limited, Normal = full), else the picture's; with `hdr=1` full; with `hdr=0` limited. `1` = always full; `2` = always limited |
| `gamut` | `1` | convert BT.2020 to BT.709 for the LEDs |
| `peak` | `203` | nits that map to full scale (100–4000) |
| `adaptiveGamma` | `1` | scene-adaptive tone curve |
| `gammaMin` / `gammaMax` / `adaptTau` | `1.15` / `1.6` / `2.0` | its range and time constant (s) |
| `gamma` | `1.5` | manual curve, used when `adaptiveGamma` is `0`. This is the brightness dial. |
| `gain` | `1.0` | straight multiplier. Above 1 it clips; prefer `gamma`. |
| `black` | `12` | black crush: zone levels at or below this go to 0 |
| `saturation` | `1.0` | chroma scale; preserves hue |
| `whiteR` / `whiteG` / `whiteB` | `1` / `1` / `1` | per-channel white balance |
| **Motion** | | |
| `alpha` | `0.25` | EMA smoothing for small changes (lower = smoother) |
| `alphaFast` / `alphaCut` | `0.75` / `18` | faster smoothing used when the frame delta exceeds `alphaCut` (scene cuts) |
| `spatial` | `0.50` | blend between neighbouring zones |
| `punch` / `punchFrames` | `0.15` / `5` | brief brightness overshoot on a cut |
| `floor` | `0` | minimum zone level. 0 keeps true blacks. Must exceed `black` to have any effect. |
| `staleMs` / `staleLevel` | `6000` / `0` | fade to this level after the picture has been frozen this long (video plane / file backend only; the sampler never fades) |
| `targetFps` | `25` | frame-rate cap (0 = uncapped) |
| **Sampling** | | |
| `bandFrac` | `0.08` | depth of the sampled border band, as a fraction of the frame |
| `zoneSample` | `3` | pixel stride inside a zone (1 = every pixel) |
| `bars` | `0` | black-bar detection. Off by default: the one switch covers rows and columns, and rows false-trigger on this plane |
| `barRows` | `0` | also detect letterbox rows (false positives on the reference TV) |
| `barThresh` / `barHold` | `18` / `8` | bar luma threshold; frames before adopting a new crop |
| **Helpers and diagnostics** | | |
| `controlUrl` | *(empty)* | live control channel URL, e.g. `http://192.168.1.10:8792/control` |
| `probeEndpoint` | *(empty)* | telemetry collector base URL, e.g. `http://192.168.1.10:8791` |
| `statsIntervalSec` | `5` | telemetry interval |
| `zoneHexAll` | `0` | report every zone's colour in telemetry, not a 12-zone sample |
| `powerStateUrl` | `http://127.0.0.1:8001/api/v2/` | the TV's own power-state API |
| `captureBackend` | `video_plane` | `video_plane`, `file` (legacy screenshot path) or `ppi` (force the DRM-fallback sampler; normally it engages by itself, see [DRM fallback](how-it-works.md#drm-fallback)) |
| **DRM fallback** (only used while the plane is DRM-withheld, or with `captureBackend` `ppi`) | | |
| `ppiZones` | `24` | spots measured round the screen edge, 4-73. More = finer picture, slower per-spot refresh (24 is about 4-5 Hz, 8 is about 12-15 Hz on the reference TV). Also in the Apps2Samsung form as an optional field. |
| `ppiSettleMs` | `-1` | wait between arming a measure slot and reading it. `-1` = the settle time your TV reports. A lower value raises the rate only if reads stay fresh; check with `pfresh`. |
| `requestWidth` / `requestHeight` | `640` / `360` | legacy file backend only (always PNG) |

`alpha` is applied **per frame**, not per unit of time, so its effective smoothing changes with the
frame rate.

---

## Live control channel

When `controlUrl` is set, the app GETs it every 250 ms and applies the body: comma-separated tokens.
`tools/control-server.py` serves that body from a local file:

```bash
python3 tools/control-server.py --bind 192.168.1.10      # this computer's LAN address
echo "run,test=1" > /tmp/amb-control                       # show the edge test pattern
echo "run,map=40,rev=0,test=0" > /tmp/amb-control
echo pause > /tmp/amb-control                              # stop all capture calls
```

**Tokens are one-shot assignments.** A token that is absent keeps its last value for the life of the
process. Write a body containing everything you want to keep, and read the state back from telemetry
rather than trusting the body.

**Values are numbers only.** The parser runs a numeric `TryParse` and skips anything that fails, so a
string-valued token is dropped silently. NaN and Infinity are rejected explicitly.

| token | range | effect |
|---|---|---|
| `pause` / `run` | | stop / resume making capture calls (the app stays alive) |
| `test` | 0/1 | four-edge colour test instead of the picture |
| `map` / `rev` / `leds` | −4096–4096 / 0/1 / 4–490 | `mapOffset` / `mapReverse` / `ledCount` |
| `alpha` / `afast` / `acut` | 0.02–1 / 0.02–1 / 0–200 | smoothing |
| `gamma` / `gain` / `black` | 1–4 / 0.1–8 / 0–200 | tone curve |
| `ag` / `gmin` / `gmax` / `atau` | 0/1 / 0.5–3 / 0.5–4 / 0.2–60 | adaptive gamma |
| `sat` / `hdr` / `range` / `gamut` / `peak` | 0–4 / 0–2 / 0–2 / 0/1 / 100–4000 | colour |
| `hdrlin` | 0/1 | HDR decode: 1 = per-channel PQ to linear light (default), 0 = the older luma-scaled code-domain path, for A/B comparison |
| `cflo` / `cfhi` | 0–255 / 0–255 (default 18 / 40) | shadow chroma fade: up to 4 codes of chroma (the size of the bias) are removed below `cflo` luma, none above `cfhi` (smoothstep between), so strong colours near black keep their saturation. Removes the TV's near-black chroma bias that reads as a green cast in dark scenes. `cfhi` ≤ `cflo` turns it off. |
| `spatial` / `punch` / `floor` | 0–1 / 0–1 / 0–255 | ambience |
| `stale` / `stalevel` | 0–600000 ms / 0–1 | stale-picture fade |
| `bars` / `brows` / `bthr` | 0/1 / 0/1 / 4–80 | black-bar detection |
| `zs` / `fps` | 1–8 / 0–120 | zone stride, frame cap |
| `cw` / `ch` | 64–960 / 64–540 | video-plane request size |
| `backend` | 0/1/2 | 0 = video plane (hands over to the fallback by itself on DRM), 1 = legacy file backend, 2 = force the DRM-fallback sampler |
| `pz` / `psleep` / `ppibars` | 4-73 / -1-200 / 0/1 | DRM fallback: spots measured, settle ms (-1 = TV-reported), crop spots to the picture when letterboxed |
| `ppigrid` / `pfresh` | 1 / 1 or 2 | DRM fallback diagnostics, read-only: 32x18 thumbnail into telemetry; freshness test at several settle times |
| `zhex` | 0/1 | report every zone in telemetry |
| `dump` | 1 | send the next frame's raw planes to the collector |
| `shutdown` | 1 | run the shutdown path (blackout, log flush) and exit |
| `crashtest` | 1 / 2 | exit abnormally (`Environment.Exit(3)` / `FailFast`) to prove the platform restarts the app |

One-shot actions (`shutdown`, `crashtest`) are ignored in the first body a process sees, so a body left holding one cannot kill every restart.

## Supervision

- **Restart:** the manifest sets `auto-restart="true"`; the TV's launcher restarts the app after an abnormal exit (measured ~22–25 s). Nothing off the TV is needed.
- **One process:** `<app data dir>/instance.lock` is held exclusively for the process lifetime; the kernel releases it on any death.
- **No restart storm:** more than 5 starts in 10 min puts the app in a 10 min cooldown (alive, strip held black, no capture calls, `phase: cooldown` report), then it starts normally.
- **No stuck pause:** a `pause` expires after the control channel has been unreachable for 120 s.
- **Visible:** telemetry `supervision` reports `lock=held starts=N/5in600s`; anything `UNAVAILABLE` means that guard is off.
- **Drift:** baked defaults are the approved look, so the control body should be just `run`. Telemetry `overrides` lists every `k=v` token in the live body; empty means the TV runs the approved defaults.

A sticky `pause` is possible: if the control host dies while the body says `pause`, the app stays
paused. That is deliberate. Resuming on a timeout could start a capture while an install is about to
kill the app, and that wedges the scaler, which is worse than a dark strip.

See [SECURITY.md](../SECURITY.md) before exposing either helper: both are unauthenticated by design.
