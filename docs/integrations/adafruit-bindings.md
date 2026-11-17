# Adafruit IO bindings for the current map

All feed keys below have the prefix `iot-cloud-night-shift-janitor.`. Commands use `1` for ON and `0` for OFF. Credentials come from `NSJ_ADAFRUIT_USERNAME` and `NSJ_ADAFRUIT_KEY`; no credentials are stored in the project.

| Dashboard control | Feed suffix | MainScene component | Controlled group |
| --- | --- | --- | --- |
| Hallway 3 / Cross Corridor | x10-entry-cross | 1437137153 | light_hall (3) |
| Entry Left | x10-entry-left | 1075005121 | light_left |
| Entry Right | x10-entry-right | 321586044 | light_right |
| Hallway 1 | x10-hallway-1 | 697261201 | light_hall (1) |
| Hallway 2 | x10-hallway-2 | 1640904679 | light_hall (2) |
| X10.07 Classroom Lights | x10-07-lights | 679190805 | Light_class_1 and Light_class_1 (1) |
| Snatcher / Weeping Angel | weeping-angel-trigger | 900148940 | WeepingAngelEncounter |
| Trigger Smilly Chase | smilly-chase-trigger | 2077709690 | SmillyChaseEncounter |
| Trigger Marce | marce-trigger | 531110029 | MarceLittleGame delegates to MarceClassroomEncounter |

The former Back Corridor switch was removed by the map update. Its dashboard block now controls the classroom feed; the old `x10-entry-back` feed is retained for history and has no scene binding.

Cloud commands apply during an active shift. Commands wait while gameplay is paused, a day transition is running, or light effects are controlling the lights. Encounters retain their gameplay, navigation, and arbitration checks. Rejected requests publish the actual state back to the dashboard.

Marce ON now requests the current classroom encounter's Rage scare after the introduction is complete and the current conversation/visit has ended. It uses a safe spawn near the player and yields to an active Smilly chase or another reserved encounter. The scare ends using its authored duration; Marce OFF dismisses an active Rage appearance without resetting introduction progress.

Current-day and campaign progress plus the existing blink metrics retain their configured feeds. The scene regression test requires every authored LightSwitchInteract to have exactly one binding and validates all event references.
