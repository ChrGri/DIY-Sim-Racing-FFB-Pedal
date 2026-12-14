# Wireless pairing

Pedals can talk to SimHub without their own USB cable, through the ESP32-S3 **bridge** (ESP-NOW).
Before that works, the bridge and every pedal must know each other's MAC address and use the same Wi-Fi channel.
The plugin guides you through this in five steps.

## Open the pairing window

HOME → **Bridge** card → **✎ Edit**. The window **Wireless Pairing** opens with the guide on top.
The step list lets you jump between steps. **Show all sections** displays every section at once (for experienced users).

## The five steps

### 1. Connect via USB

- Plug the bridge into the PC via USB. It connects by itself (USB HID).
- Plug each pedal in via USB-C and connect it on its HOME card with its COM port.
- On each pedal card, switch **Wireless (via bridge)** **off** while pairing, so the USB connection is used.

The checklist in this step shows which devices are connected via USB.

> [!IMPORTANT]
> A pedal learns the bridge's MAC address **only** through the sync in step 5, and only while it is connected via USB.
> There is no way to teach it wirelessly afterwards.

### 2. Clear MAC list

**Clear MAC List** clears the MAC table in the plugin, so no old or wrong entries from earlier pairings remain.

### 3. Detect devices

**Auto-Detect** asks the bridge and every USB-connected pedal for its factory MAC address and fills the table (Bridge, Clutch, Brake, Throttle).

- Use **🔔 Beep** to check which physical pedal a row belongs to.
- If a "Pedal Role Mismatch" message appears, the pedal on that USB port identifies itself as a different role (for example "Throttle" on the Brake port).
  The MAC is then **not** taken over automatically. Check which pedal is connected to which card.

### 4. Choose Wi-Fi channel

**🔍 Scan Spectrum** shows how busy the 2.4 GHz channels around you are. Pick a quiet channel (1–13, default 11).
Background: [ESP-NOW and Wi-Fi interference](../development/espnow_wifi_interference_and_channel_selection.md), [bridge placement](../espnow_pcb_and_bridge_placement_guide.md).

### 5. Sync to all devices

**Sync to All Devices** writes the MAC table and the channel into the EEPROM of the bridge and of every USB-connected pedal.
The plugin checks first and warns:

- **Bridge MAC Unknown**: the bridge row has no MAC yet. Syncing now would write an empty bridge address into the pedal. Connect the bridge and run step 3 again.
- **Duplicate Pedal MAC Address**: two roles have the same MAC (usually a mixed-up COM port). Run step 3 again, ideally with one pedal at a time.

Then:

1. Unplug the USB cables of the pedals.
2. Switch **Wireless (via bridge)** back **on** on each pedal card.
3. The pedals connect to the bridge. The Bridge card shows the connected pedals.

The telemetry section in this step shows signal strength (RSSI) and packet rates per pedal:
around −45 dBm is excellent, −70 dBm good, −85 dBm weak.

## Change the channel later

Connect all devices via USB (step 1), choose the new channel (step 4) and **Sync to All Devices** again.
The bridge and the pedals must always use the same channel.

## Troubleshooting

**The MAC is not detected**
- Is the pedal connected on its HOME card via USB?
- Is *Wireless (via bridge)* switched off on that card?
- Run Auto-Detect again.

**The pedal stays on "Read Pedal Config" wirelessly, although it worked via USB**
- Almost always the bridge MAC was never written to this pedal. This happens when the last sync ran while the bridge row was still empty.
- Check: the pedal's boot log (card → **Logs**) shows `[MAC] Configured Bridge MAC: …`. If it says `00:00:00:00:00:00`, the bridge MAC is missing.
- Fix: connect the bridge and the pedal via USB, run Auto-Detect so the bridge row shows a real MAC, then sync again.

**The pedal does not connect wirelessly**
- Bridge MAC written to the pedal? (boot log, see above)
- Same Wi-Fi channel on the bridge and the pedal?
- Signal too weak? See [bridge placement](../espnow_pcb_and_bridge_placement_guide.md).

**The pedal drops out during a session ("Pedal:N Disconnected" in the bridge log)**

A pedal reports `[ESPNOW TX] Unhealthy` in the bridge log whenever sending had problems in the last 5 s:

| Field | Meaning |
|---|---|
| `Fail` | Packets sent but not acknowledged: radio problem (signal, channel, distance). |
| `Err` | Packets the pedal could not even hand to the radio. |
| `lastErr` | Reason of the last `Err`, e.g. `ESP_ERR_ESPNOW_NO_MEM` (radio send buffers full). |
| `noMem` | How many `Err` were `ESP_ERR_ESPNOW_NO_MEM`. |
| `heap` / `min` / `blk` | Free memory now, lowest free memory since boot, largest free block (bytes). |

`Fail` rising means the radio link is the problem. `Err` rising while `Fail` stays at 0 means the pedal itself cannot send, so the radio is not the cause. Without problems the pedal logs `[HEAP] free=… min=… blk=…` once a minute. If `free`/`min` keep falling over a session, memory is leaking. If `free` stays fine but `blk` gets small, memory is fragmented. Please post these lines when you report a drop-out.

## How it works (background)

- ESP-NOW in pure **unicast** mode, no broadcast frames. Each device uses its factory MAC address (eFuse).
- The routing table (`DapMacAddresses_t`: MACs of bridge, clutch, brake, throttle plus the Wi-Fi channel) is stored at EEPROM offset 0, separate from the pedal config (offset 64).
- Every send (bridge ↔ pedal and pedal ↔ pedal for rudder sync) goes through one flow-controlled send path per device, so the radio queue is never flooded, also at the 2 ms rudder-sync rate.
- Several rigs in the same room do not interfere: a packet addressed to your throttle's MAC is never received by another radio.
