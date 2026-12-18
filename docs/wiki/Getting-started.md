# Getting started

This page takes you from a freshly built pedal to a tuned pedal in SimHub.
Hardware assembly is covered in the [GitHub wiki](https://github.com/ChrGri/DIY-Sim-Racing-FFB-Pedal/wiki).

## 1. Install the plugin

Copy `DiyFfbPedal.dll` into the SimHub folder and start SimHub. The plugin shows the **HOME** dashboard.
Later updates are offered in the **System** card (Plugin Version). Left-click updates, right-click opens the rollback window.

## 2. The HOME dashboard

HOME shows one card per device:

| Card | What you do there |
|---|---|
| **System** | Apply a profile (dropdown) or open **Manage…**, auto profile switch, vJoy output. **System Tools**: Live Plot, Rudder, Open WebUI, System Settings |
| **Bridge** | Status of the ESP-NOW bridge, Wi-Fi channel, connected pedals. **✎ Edit** opens the Wireless Pairing window |
| **Clutch / Brake / Throttle** | Connection (USB COM port or *Wireless (via bridge)*), live force/travel/joystick values, config dropdown, **✎ Edit** opens the Config Editor |
| **Add Pedal or Bridge** | Registers a new device |

A bar above the cards lists what needs attention (plugin or firmware updates, a wireless pedal without a bridge, …).
When everything is fine it shows "All devices ready".

Each device card has **Restart**, **Logs** and **Firmware** buttons. Rarely used values (versions, protocol, debug flags, trace recording) are hidden under **▸ Details**.

## 3. Flash the firmware (new devices only)

A new pedal or bridge needs the firmware first:

1. Click **Add Pedal or Bridge** and then **⚡ USB Flash…** ("New device without firmware?").
2. Choose the hardware, the COM port and click **Flash Firmware**.
   If the connection fails, hold BOOT, press and release RST, then click Flash again.

Devices that already run the firmware are updated from their card: **Firmware → Update over Wi-Fi (OTA)** or **Flash over USB**.
A "⚠ Firmware update available" hint on a card links there directly.

## 4. Add a pedal or the bridge

**Add Pedal or Bridge** opens the connection wizard:

1. Select the device (Clutch, Brake, Throttle or Bridge).
2. Choose the connection:
   - **USB (COM Port)**: for a wired connection, and always for the first wireless pairing. Pick the COM port (the list refreshes when you open it).
     DIY control boards V4–V8 talk to the plugin over the ESP32's **native USB port** (the one that also carries the joystick), not over the UART/programming port. After updating a V4, V5 or V6 board to this firmware, move the cable to the native USB port; the COM port number changes.
   - **Wireless (ESP-NOW Bridge)**: only if the pedal is already paired. New pedals are paired in the [Wireless pairing](Wireless-pairing.md) window.
3. **Connect & Add Pedal**. Tick *Auto-connect this pedal on startup* to connect automatically when SimHub starts.

## 5. Set up and tune the pedal (Config Editor)

Click **✎ Edit** on a pedal card. The Config Editor guides you through seven steps. Each step has a **📖 Open guide** button.

| Step | Name | Kind | Short version |
|---|---|---|---|
| 1 | Enter your hardware | Setup, once per pedal | Load cell capacity, spindle pitch, regen handling, kinematics A–D. Press the pedal by hand: the force must rise, otherwise switch *Invert load cell signal*. If homing runs away from the endstop, switch *Invert servo direction*. |
| 2 | Servo | Setup, once per pedal | In *Servo Registers*: **Load from servo → Reset to recommended → Flash to servo**, then power-cycle the servo. Repeat after a firmware update. Details: [iSV57 tuning guide](https://github.com/ChrGri/DIY-Sim-Racing-FFB-Pedal/wiki/iSV57-Servo-Register-Tuning-Guide) |
| 3 | Force curve | Tune, saved in the config | Travel range, preload, maximum force, curve shape (right-click adds or removes points). Background: [Pedal theory](https://github.com/ChrGri/DIY-Sim-Racing-FFB-Pedal/wiki/Pedal-theory) |
| 4 | Dynamics & filter | Tune | Pedal mass, damping, friction, soft endstop and load cell filter. Change one value at a time and watch the Live Plot (HOME → System Tools). Background: [Admittance model](https://github.com/ChrGri/DIY-Sim-Racing-FFB-Pedal/wiki/Admittance-model) |
| 5 | Game output | Tune | Game output curve and max game output. The game sees force (typical for the brake) or travel (clutch, throttle). Background: [Joystick out](https://github.com/ChrGri/DIY-Sim-Racing-FFB-Pedal/wiki/Pedal-Joystick-out-and-comunication-with-Simhub) |
| 6 | Effects | Tune | ABS/TC, bite point, minimum effect force and your own script effects. Examples: [script effects](../script_effects_examples.md). Which effects are active per game or car is set in the [profiles](Profiles.md). |
| 7 | Save | Keep | Save the changes in a config file and on the pedal (see [Saving configs](#saving-configs)). |

### Hardware values: keep & store

- When the hardware values are correct, tick **Values confirmed: lock this page for this pedal**. The step shows a ✔.
- **Keep these values when applying configs or profiles (all pedals)** protects your hardware values from being overwritten by a downloaded config.
- **Copy to the other pedals…** copies the hardware values (load cell, spindle pitch, directions, regen, safety, kinematics, homing) to the other two pedals.
- **Save to pedal…** writes them to the pedal (together with the config you are editing). Restart the pedal afterwards so they take effect.

### Saving configs

All changes apply live, but they are not kept yet. Step 7 (**Save**) shows what is still missing and has the buttons for it:

1. **Overwrite current config** or **Save As...** saves the changes in a config file on the PC.
2. **Save to pedal** stores this config in the pedal. The pedal then starts with it, also without SimHub. The pedal must be connected.

The same buttons are at the top of the window for saving in between.
The config name shows the state: `(on pedal)` means this config is saved on the pedal,
`not saved on pedal` means the pedal has no saved config and starts with built-in defaults (HOME also shows a warning),
`on pedal: X` means the pedal has another config saved (for example because a profile applied this one).

**Browse online configs…** downloads configs shared by other users.

The config dropdown on the pedal card applies a saved config directly.
