# iSV57 factory parameters: 90 W, 130 W, 180 W

Source: Stepperonline iSV-T software (`iSV-T_software.zip`), folder `Factory Parameters`,
files `Factory Parameters-ISV57T-90/130/180.lsr` (drive version 3.02). Plain text,
`index=value`; the index is the linear register number used in the firmware
(`pr_X_00` in `ESP32/include/isv57communication.h`: Pr0 25, Pr1 40, Pr2 30, Pr3 30,
Pr4 50, Pr5 40, Pr6 40, Pr7 50 registers = 305).

All 305 registers next to our recommended sets: [isv57_factory_vs_firmware.csv](isv57_factory_vs_firmware.csv)
(columns: factory 90 W / 130 W / 180 W, `fw` = silent set from `isv57_tunedParameters.h`,
`smooth` = overrides of the smooth set).

## Differences between 130 W and 180 W

| Area | Register | 90 W | 130 W | 180 W | recommended set |
|---|---|---|---|---|---|
| Motor model | Pr7.14 power selection | 90 | 130 | 180 | 130 |
| | Pr7.15 motor model | 1 | 2 | 3 | 2 |
| | Pr7.12 rated current (0.01 A) | 509 | 763 | 1060 | 763 |
| | Pr7.17 max current (%) | 250 | 250 | 189 | 250 |
| | Pr7.13 rotor inertia | 28 | 40 | 52 | 40 |
| | Pr7.06 phase resistance | 120 | 82 | 53 | 82 |
| | Pr7.07 D/Q inductance | 120 | 84 | 58 | 84 |
| | Pr7.08 back EMF | 55 | 56 | 57 | 56 |
| Current loop | Pr7.00 gain | 800 | 880 | 1000 | 500 |
| | Pr7.01 integral time | 240 | 260 | 200 | 50 |
| Calibration (?) | Pr7.02 rotor angle compensation | 75 | 106 | 45 | 106 |
| | Pr7.18 encoder index angle compensation | 76 | 106 | 71 | 338 |
| | Pr5.14 / Pr5.15 | -221 / -263 | -222 / -264 | -2225 / -4518 | -2241 / -4117 |
| | Pr5.37 / Pr0.22 | 143 / 0 | 37 / 1 | 332 / 0 | 322 / -729 |
| Gains | Pr1.00 / 1.01 / 1.02 | 390 / 220 / 250 | 390 / 220 / 250 | 320 / 180 / 310 | own values |
| | Pr1.15 gain switching | 10 | 10 | 0 | 10 |
| Auto tuning | Pr0.03 stiffness / Pr0.04 inertia ratio | 13 / 300 | 12 / 600 | 11 / 250 | 9 / 110 |

The recommended set's calibration-like values (Pr7.18, Pr5.14, Pr5.15, Pr5.37, Pr0.22)
match none of the factory files: they were read from one individual servo. Their meaning
is not documented ("reserved").

## Consequence in the plugin

The servo register editor treats Pr7.02-Pr7.18 and Pr0.21, Pr0.22, Pr5.14, Pr5.15, Pr5.37
as set by the servo itself: they are shown greyed out ("set by servo"), can't be edited and
are never written (Reset to recommended, Import, Flash to servo); the servo keeps its own
values. Pr0.21, Pr0.22, Pr5.15 and Pr7.18 read differently on every servo.
If the servo reports another motor than 130 W (Pr7.14), the editor warns before writing the
gains, which were tuned on a 130 W motor.

A servo that got the 130 W motor registers written earlier (older plugin versions) should be
reset to factory defaults (Servo Register Editor → Reset to factory, then power-cycle).
