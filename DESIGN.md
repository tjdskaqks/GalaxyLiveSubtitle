---
version: 1.7.0
name: GalaxyLiveSubtitle OLED Dark
description: "Samsung One UI OLED True Black canvas paired with Linear-inspired chromatic restraint, translucent specular hairlines, Emil Kowalski 110–200ms ease-out motion physics, and Lucide 24x24 2dp vector iconography."

colors:
  canvas: "#000000"
  chrome-bar: "#080B12"
  dock-surface: "#0C1018"
  card-surface: "#141923"
  sub-surface: "#1C2432"
  border-hairline: "rgba(255, 255, 255, 0.11)"
  border-strong: "rgba(255, 255, 255, 0.20)"
  accent-cyan: "#38BDF8"
  accent-blue: "#0284C7"
  accent-selected-bg: "#0E4A6E"
  text-primary: "#FFFFFF"
  text-secondary: "#CBD5E1"
  text-muted: "#94A3B8"
  info-bg: "#1E3A8A"
  info-fg: "#BFDBFE"
  success-bg: "#065F46"
  success-fg: "#A7F3D0"
  success-solid: "#059669"
  warn-bg: "#451A03"
  warn-fg: "#FEF3C7"
  warn-border: "#FBBF24"
  warn-solid: "#D97706"
  danger-solid: "#DC2626"
  neutral-bg: "#334155"
  neutral-fg: "#E2E8F0"
  ripple-light: "rgba(255, 255, 255, 0.19)"

typography:
  display-hero: { fontSize: "19.5sp", fontWeight: 700, lineHeight: 1.20, tracking: "-0.02em" }
  section-title: { fontSize: "16sp", fontWeight: 700, lineHeight: 1.30, tracking: "-0.01em" }
  control-label: { fontSize: "13.5sp", fontWeight: 600, lineHeight: 1.35 }
  body: { fontSize: "13sp", fontWeight: 400, lineHeight: 1.42 }
  caption: { fontSize: "12sp", fontWeight: 400, lineHeight: 1.38 }
  micro-badge: { fontSize: "11.5sp", fontWeight: 700, lineHeight: 1.20 }
  tabular-nums: "tnum (applied to all live numeric counters, sliders, storage stats, and progress)"

radii:
  card: "24dp"
  banner: "20dp"
  control-strip: "16dp"
  button-and-input: "12dp"
  overlay-card: "12dp"
  pill-and-chip: "999dp"

spacing:
  grid-unit: "4dp"
  scale: ["4dp", "8dp", "12dp", "16dp", "20dp", "24dp"]
  min-touch-target: "48dp"

motion:
  ease-out: "cubic-bezier(0.23, 1, 0.32, 1)"
  sheet-curve: "cubic-bezier(0.32, 0.72, 0, 1)"
  press-duration: "110ms"
  press-scale: 0.97
  fade-in: "140ms"
  fade-out: "200ms"
  tab-transition: "180ms"
  reduced-motion: "Skip scale/translation/fades when ValueAnimator.AreAnimatorsEnabled() is false or AnimatorDurationScale == 0"
---

# GalaxyLiveSubtitle Design System (`DESIGN.md`)

> Modeled after the [`VoltAgent/awesome-design-md`](https://github.com/VoltAgent/awesome-design-md) specification, Meta `Astryx` token isolation, `Linear` OLED chromatic restraint, and [`emilkowalski/skills`](https://github.com/emilkowalski/skills) motion craft. All tokens map 1:1 to `src/GalaxyLiveSubtitle.Android/Platform/AndroidUiFactory.cs`.

---

## 1. Visual Theme & Atmosphere

- **Core Mood**: Quietly precise, zero-glare OLED dark utility crafted for Samsung Galaxy flagships. The app stays visually invisible during video watching and calm, legible, and thumb-friendly during setup.
- **Philosophy**: True Black (`#000000`) canvas saves AMOLED power and eliminates harsh glare in dark rooms. Surfaces step upward in brightness rather than casting drop shadows. Color is reserved strictly for status and primary action hierarchy.

## 2. Color Palette & Roles (3-Tier Semantic Tokens)

| Semantic Token (`AndroidUiFactory`) | Hex / RGBA | Functional Role |
| --- | --- | --- |
| `CanvasOledBlack` | `#000000` | Root activity & scroll background (AMOLED pixel-off) |
| `ChromeBar` | `#080B12` | Bottom 4-tab navigation bar surface |
| `DockSurface` | `#0C1018` | Sticky bottom Primary CTA dock |
| `CardSurface` | `#141923` | One UI Focus Block section cards (`24dp` radius) |
| `SubSurface` | `#1C2432` | Nested rows, segmented control tracks, inputs, chips |
| `BorderHairline` | `rgba(255,255,255,0.11)` | Subtle 1dp specular hairline for cards, dividers, overlay cards |
| `BorderStrong` | `rgba(255,255,255,0.20)` | Input default border, secondary chips |
| `AccentBlue` / `AccentCyan` | `#0284C7` / `#38BDF8` | Primary brand accent, active focus rings, SeekBar/ProgressBar tint |
| `AccentSelectedBg` | `#0E4A6E` | Active nav pill, selected choice chips |
| `TextPrimary` / `TextSecondary` / `TextMuted` | `#FFFFFF` / `#CBD5E1` / `#94A3B8` | Strict 3-step ink hierarchy |
| `SuccessBg` / `SuccessFg` / `SuccessSolid` | `#065F46` / `#A7F3D0` / `#059669` | Ready/Running status, Start Subtitles CTA, Hot-Swap active |
| `WarnBg` / `WarnFg` / `WarnBorder` / `WarnSolid` | `#451A03` / `#FEF3C7` / `#FBBF24` / `#D97706` | Protected-audio fallback banners, pending required cues |
| `DangerRed` | `#DC2626` | Stop Subtitles CTA, destructive model deletion |

## 3. Typography Rules

- **Font Family**: Android system sans (`One UI Sans` / `Roboto` fallback) for crisp Korean Hangul + Japanese Kanji/Kana + Latin rendering.
- **Korean Readability**: Multi-line descriptive copy uses `lineSpacingMultiplier = 1.38f–1.42f`.
- **Tabular Figures (`tnum`)**: Every live-updating number (`_fontSizeLabel`, `_alphaLabel`, `_storageStatusText`, checklist counts, progress percentages) sets `FontFeatureSettings = "tnum"` so values never jitter horizontally.

## 4. Component Stylings & Interactive States

- **Action Buttons (`CreateActionButton`)**: Minimum `48dp` touch height (`52dp` for sticky Primary CTA), `12dp` concentric radius, `RippleDrawable(RippleLight)`, plus Emil Kowalski `scale(0.97)` press feedback (`110ms ease-out`) and semantic Android haptics.
- **Toggle Switches (`CreateToggleSwitch`)**: Custom `StateListDrawable` pill track (`52×28dp`) and circular thumb (`24×24dp`) with explicit OFF border (`#94A3B8`) and ON cyan border (`#38BDF8`) so dark-mode visibility never washes out.
- **Inputs & Sliders**: `EditText` uses `CreateFocusedInputBackground` (`BorderStrong` → `AccentCyan` `1.5dp` on focus). `SeekBar` and `ProgressBar` use `AccentCyan` progress tint on `SubSurface` track.
- **Bottom 4-Tab Bar**: Lucide `24×24` (`strokeWidth=2dp`, round cap/join) vector icons inside a `56×30dp` Material 3 Active Pill (`AccentSelectedBg` when active, `Transparent` when inactive).
- **Floating Subtitle Overlay**: 4 WCAG 2.2 themes (`CinemaScrim` AAA, `SoftTranslucent` AA+, `CleanOutline` true stroke, `HighContrastYellow` AAA), specular 1dp hairline on scrim cards, Lucide `shield_check` / `sparkles` / `captions` indicators, independent Portrait & Landscape drag coordinates.

## 5. Layout Principles

- **4dp / 8dp Grid**: Standard margins and paddings stick to `4 / 8 / 12 / 16 / 20 / 24 dp`.
- **Concentric Radii**: `24dp` card with `12–16dp` padding houses `12dp` buttons/inputs; `16dp` segmented track with `4dp` padding houses `12dp` segments.
- **Thumb Zone**: Primary start/stop CTA and 4-tab navigation live permanently at the bottom above Android Edge-to-Edge `WindowInsets`.

## 6. Depth, Elevation & Motion Tokens

- **Depth**: Surface brightness hierarchy + `1dp` specular `BorderHairline` instead of dark-mode drop shadows.
- **Motion Physics (`AndroidUiFactory`)**:
  - `CreateEaseOutInterpolator()`: `PathInterpolator(0.23f, 1f, 0.32f, 1f)` — **never use `ease-in` on UI**.
  - `CreateSheetInterpolator()`: `PathInterpolator(0.32f, 0.72f, 0f, 1f)` — panels and drag releases.
  - **Frequency Rule**: Zero animation on per-token streaming subtitle text updates; animate only state boundaries (overlay enter `140ms` with `0.97→1.0` scale + `4dp` lift, exit `200ms` with `Gone` cleanup, final translation settle `140ms`, tab switch `180ms`).
  - **Interruptibility**: Never reset `Alpha = 0f` or snap to `1f` when interrupting a fade-out; retarget smoothly from current property values.
  - **Reduced Motion**: Always check `AndroidUiFactory.IsReducedMotionEnabled(context)` before animating.

## 7. Do's and Don'ts

- **Do**: Reference `AndroidUiFactory` semantic tokens exclusively; attach Ripple + `scale(0.97)` + semantic haptics to interactive controls; keep `>= 48dp` touch targets; declare explicit `(IntPtr, JniHandleOwnership)` constructors on every `Java.Lang.Object` subclass.
- **Don't**: Hardcode raw `Color.Rgb(...)` in `SettingsActivity` or `OverlayWindowManager`; use `ease-in` or `> 300ms` UI fades; animate high-frequency streaming token text; show dead disabled primary CTAs without an actionable next step.

## 8. Responsive Behavior

- **Edge-to-Edge (`API 35+`)**: `ShellWindowInsetsListener` lifts bottom chrome cleanly above Samsung 3-button / gesture navigation bars and IME keyboards.
- **Portrait vs. Landscape**: `AudioCaptureForegroundService.OnConfigurationChanged` triggers `OverlayWindowManager.OnConfigurationChanged()`, maintaining independent Portrait and Landscape drag coordinates so 9:16 Reels custom offsets never collide with 16:9 Landscape videos.

## 9. Agent Prompt Guide

When generating or modifying Android UI in this repo:
1. Read `DESIGN.md` and reuse `AndroidUiFactory` tokens, `CreateActionButton`, `CreateToggleSwitch`, `StyleSeekBar`, `StyleProgressBar`, `CreateFocusedInputBackground`, and `ic_lucide_*.xml` drawables.
2. Never add C# primary constructors to any `Java.Lang.Object` subclass (`AndroidStartupSafetyTests` enforces explicit `(IntPtr, JniHandleOwnership)` constructors).
3. Run `dotnet test` and `dotnet build -c Release` with 0 C# warnings before finishing.
