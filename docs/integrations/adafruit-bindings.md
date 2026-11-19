# Adafruit IO bindings for the current map

All feed keys below have the prefix `iot-cloud-night-shift-janitor.`. Commands use `1` for ON and `0` for OFF. Credentials come from `NSJ_ADAFRUIT_USERNAME` and `NSJ_ADAFRUIT_KEY`; no credentials are stored in the project.

| Dashboard control (tên hiển thị) | Feed key suffix | Old feed key (rename it) | MainScene switch | Component id |
| --- | --- | --- | --- | --- |
| Hành lang ngang gần thang máy | x10-hanh-lang-ngang-gan | x10-entry-right | Lower_Cross Switch | 321586044 |
| Sảnh giữa | x10-sanh-giua | x10-entry-left | Gallery Switch | 1075005121 |
| Hành lang ngang cuối tầng | x10-hanh-lang-ngang-xa | x10-entry-cross | Upper_Cross Switch | 1437137153 |
| Hành lang dọc phía thang máy | x10-hanh-lang-doc-thang-may | x10-hallway-2 | Main Switch | 1640904679 |
| Hành lang dọc phía xa | x10-hanh-lang-doc-xa | x10-hallway-1 | West_High Switch | 697261201 |
| Phòng học North B | x10-phong-hoc-north-b | x10-07-lights | North_B Switch | 2143136902 |
| Nhà vệ sinh | x10-nha-ve-sinh | x10-entry-back | Restroom Switch | 1479833560 |
| Snatcher / Weeping Angel | weeping-angel-trigger | (unchanged) | WeepingAngelEncounter | 900148940 |
| Trigger Smilly Chase | smilly-chase-trigger | (unchanged) | SmillyChaseEncounter | 2077709690 |
| Trigger Marce | marce-trigger | (unchanged) | MarceLittleGame delegates to MarceClassroomEncounter | 531110029 |

The seven light feeds are exactly the seven switches of the hunt-night "Tắt điện" objective (5 corridor switches on the panel by the elevator, the North B classroom and the restroom). The other tenth-floor classroom switches have no feed. Rename the existing feeds on Adafruit IO (Feed > Edit: Name and Key) rather than creating new ones, so dashboard blocks and history are kept; the game must use the new keys from the same moment.

Cloud commands apply during an active shift. Commands wait while gameplay is paused, a day transition is running, or light effects are controlling the lights. Encounters retain their gameplay, navigation, and arbitration checks. Rejected requests publish the actual state back to the dashboard.

Marce ON now requests the current classroom encounter's Rage scare after the introduction is complete and the current conversation/visit has ended. It uses a safe spawn near the player and yields to an active Smilly chase or another reserved encounter. The scare ends using its authored duration; Marce OFF dismisses an active Rage appearance without resetting introduction progress.

Current-day and campaign progress plus the existing blink metrics retain their configured feeds. The scene regression test requires every authored LightSwitchInteract to have exactly one binding and validates all event references.
