# Rudder

Two pedals can work together as a rudder (airplane) or anti-torque pedal set (helicopter):
pushing one pedal moves the other one back, like a mechanical linkage. The pedals sync with each other directly over ESP-NOW.

## Requirements

- The bridge is connected and the pedals are [paired](Wireless-pairing.md) and connected **wirelessly**.
- Throttle plus brake **or** clutch:

| Connected pedals | Rudder pair |
|---|---|
| Brake + Throttle | Brake and Throttle |
| Clutch + Throttle | Clutch and Throttle |
| Clutch + Brake + Throttle | Clutch and Throttle |

If these conditions are not met, the **Rudder** button on the System card is greyed out.

## Use it

1. HOME → **System** card → System Tools → **Rudder**. The Rudder window opens.
2. Choose the **mode**: *Airplane*, *Helicopter*, *Airplane with Toe Brake* or *Toe Brake*.
3. Click **Rudder** next to the mode to start the rudder. Click it again to return to normal pedal operation.
4. In the toe brake modes, **Toe Brake: OFF (Yaw)** switches between yaw and toe brake.

The log on the left shows what the pedals report.

## Settings

| Section | Content |
|---|---|
| Rudder force curve | Force over travel of the rudder pedals |
| Joystick mapping | What the game receives |
| Dynamic / RPM / Acceleration | Effects for the rudder pedals |

**📖 Flight Docs ↗** opens the background document
[Rudder modes & flight dynamics](../rudder_modes_flight_dynamics.md): how real rudder and anti-torque pedals behave and how this is modelled.
