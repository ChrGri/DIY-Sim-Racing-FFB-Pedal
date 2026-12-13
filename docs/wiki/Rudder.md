# Rudder

Two pedals can work together as a rudder (airplane) or anti-torque pedal set (helicopter):
pushing one pedal moves the other one back, like a mechanical linkage. The pedals sync with each other directly over ESP-NOW.

## Requirements

- The bridge is connected and the pedals are [paired](Wireless-pairing.md) and connected **wirelessly**.
- At least two of the three pedals.

Which two pedals form the rudder is chosen with **Pedals** in the Rudder window.
The pedal with the lower position (clutch < brake < throttle) is the left rudder pedal, the other one the right rudder pedal.

| Pedals setting | Rudder pair (left + right) |
|---|---|
| Auto | Clutch + Throttle if connected, else Brake + Throttle, else Clutch + Brake |
| Clutch + Throttle | Clutch and Throttle |
| Brake + Throttle | Brake and Throttle |
| Clutch + Brake | Clutch and Brake |

The pedal pair can only be changed while the rudder is off.
If fewer than two pedals are connected, the **Rudder** button on the System card is greyed out.
Free pair selection needs plugin, bridge and pedal firmware with protocol version 177 or newer.

## Use it

1. HOME → **System** card → System Tools → **Rudder**. The Rudder window opens.
2. Choose the **mode**: *Airplane*, *Helicopter*, *Airplane with Toe Brake* or *Toe Brake*.
3. Choose the **Pedals** for the rudder (Auto by default).
4. Click **Rudder** next to the mode to start the rudder. Click it again to return to normal pedal operation.
5. In the toe brake modes, **Toe Brake: OFF (Yaw)** switches between yaw and toe brake.

The log on the left shows what the pedals report.

## Settings

| Section | Content |
|---|---|
| Rudder force curve | Force over travel of the rudder pedals |
| Joystick mapping | What the game receives |
| Dynamic / RPM / Acceleration | Effects for the rudder pedals |

**📖 Flight Docs ↗** opens the background document
[Rudder modes & flight dynamics](../rudder_modes_flight_dynamics.md): how real rudder and anti-torque pedals behave and how this is modelled.
