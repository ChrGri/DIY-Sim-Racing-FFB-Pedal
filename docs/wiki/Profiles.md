# Profiles

A **config** holds all settings of one pedal (force curve, travel, dynamics, effects).
A **profile** combines one config per pedal with the effect settings (ABS/TC, bite point, script effects).
Profiles can be applied by hand or switched automatically by game or car.

Profile files are stored as JSON in `SimHub\PluginsData\Common\DiyFfbPedal\profiles\`.

## Apply a profile

- **By hand**: HOME → **System** card → choose the profile in the **Profile** dropdown. It is applied to all pedals at once.
- **Automatically**: switch on **Auto profile switch** in the System card. When a game session starts, the plugin looks for a profile bound to the current **car ID** first, then to the current **game**.
- **By button or key**: use SimHub's controls and events with the plugin actions `ApplyProfile`, `NextProfile`, `PreviousProfile` or your own profile shortcuts (see below).

## Create and edit profiles

HOME → System card → **Manage…** opens the **Profile Editor**.

### Profile list

Right-click the list (or a profile) for:

| Entry | Effect |
|---|---|
| Add new Profile | Creates an empty profile |
| Read | Loads the profile into the editor on the right, without applying it |
| Apply | Applies the profile to the pedals now |
| Overwrite | Saves your edits into the selected profile |
| Save as New Profile | Saves the editor content as a new profile |
| Rename / Delete | Renames or deletes the profile file |
| Refresh List | Re-reads the folder (for files added outside the plugin) |
| Open folder | Opens the profiles folder in Explorer |

### Game or car binding

- **Game or Car ID**: one SimHub game code or car ID (exact match, case ignored).
- **Current Game** / **Current Car** fill in what SimHub detects right now. **Clear** removes the binding.

### Configs per pedal

For Clutch, Brake and Throttle choose a saved config (from `PluginsData\Common\DiyFfbPedal\configs\`).
**Clear** leaves that pedal unchanged when the profile is applied.

Tip: if *Keep these values when applying configs or profiles* is on in the Config Editor (step 1), your hardware values stay untouched when a profile is applied.

### Effects and scripts

Under each pedal:

- **ABS**, **TC** and **B.P** (bite point) switch these effects on or off for this profile.
- **Scripts (N)** opens the script binding for this pedal (`N` = number of bound scripts):
  1. Choose a script (from `PluginsData\Common\DiyFfbPedal\effects\`) and click **+ Add**. Any number per pedal; one file can be used on several pedals.
  2. Set **Enabled** and the **Gain** per profile, or **Remove** a script.
  3. Click **OK**, then **Overwrite** (or **Save as New Profile**).

> [!IMPORTANT]
> Script effects only run after you confirmed the safety notice in the Config Editor, step 6 (Effects) → script panel.
> Examples: [script effects](../script_effects_examples.md).

### Shortcuts

The **Shortcut** tab of the Profile Editor binds profiles to named SimHub actions (*Custom Action Name* → *Profile Binding*).
Assign a button to these actions in SimHub's controls settings. A new action name takes effect after restarting SimHub.
