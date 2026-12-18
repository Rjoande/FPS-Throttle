# Changelog

## v0.2.2

### Added
- The snapshot line also gives the median frame and work time of the last two seconds, which a single stall does not distort.

### Fixed
- Lever "Secondary effects" left a vessel's effect camera and particles running if that vessel had just lost a part.
- Lever "Secondary effects" now also removes the effect camera that Firefly 1.0.6 leaves behind when a vessel is destroyed.

## v0.2.1

### Fixed
- Lever "Debris" ignored pieces that the game does not class as debris, such as station modules. Any uncrewed piece that came off the active vessel during the flight now counts; the "Keep" boxes still protect crew seats and command parts.
- Changing an option of the "Debris" lever made every piece load and unload again.

## v0.2.0

### Added
- Lever "Secondary effects": Firefly re-entry effects are kept on the active vessel only while the governor is in Alert or above.
- Lever "Debris": debris is unloaded 150 m from the active vessel (adjustable) while the governor is in Limit or above. Crewed vessels, the target, and by default debris with crew seats, command parts, asteroids and comets are left alone.
- The window and the snapshot line show the frame rate cap in force; the snapshot line also counts Firefly's effect cameras.

### Fixed
- With vertical sync or a frame limiter at or below the target frame rate, the governor never returned to Rest and the levers stayed tightened. A frame held at the cap now counts as on target, and the levers are released on trial.
- Text updates of an AvionicsSystems screen destroyed outside the cockpit view stayed suspended instead of ending.

### For modders
- On/off levers take `fromState` in their `LEVER` node.

## v0.1.0

### Added
- Frame monitor: frame time, work time without the wait for vertical sync, physics steps per frame and cost of a physics step.
- Governor with four states (Rest, Alert, Limit, Emergency) that tightens and relaxes the levers to hold a target frame rate, with a lower target near launch sites.
- Lever "Far statics": launch sites and other static scenery far from the active vessel are switched off and come back when approaching.
- Lever "MAS screens": text updates of AvionicsSystems screens are paused outside the cockpit view and rate-limited inside it; screen cameras are switched off outside the cockpit view.
- In-game window (toolbar button) with live readings, per-lever switches, target settings and a "Log snapshot" button that writes the readings to `KSP.log`.

### For modders
- Defaults live in the `FPSTHROTTLE` config node and can be changed with ModuleManager.
