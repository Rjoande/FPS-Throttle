# Changelog

## v0.3.0

### Added
- Frame monitor: frame time, physics steps per frame, cost of a physics step and the mod's own cost.
- Governor with four states (Rest, Alert, Limit, Emergency) that tightens and relaxes the levers to hold a target frame rate, with a lower target near launch sites. A frame held at the vertical sync or frame limiter cap counts as on target.
- Lever "Far statics": launch sites and other static scenery far from the active vessel are switched off and come back when approaching.
- Lever "MAS screens": text updates of AvionicsSystems screens are paused outside the cockpit view and rate-limited inside it; screen cameras are switched off outside the cockpit view.
- Lever "Secondary effects": from Alert up, Firefly re-entry effects are kept on the active vessel only, and the effect cameras Firefly 1.0.6 leaves behind are removed.
- Lever "Debris": from Limit up, debris and uncrewed pieces that came off the active vessel are unloaded 150 m away (adjustable). Crewed vessels and the target are never touched; pieces with crew seats, command parts, asteroids and comets are left alone unless their box is unticked.
- In-game window (toolbar button) with live readings, per-lever switches and options, target settings, and a "Log snapshot" button that writes the readings to `KSP.log`.

### For modders
- Defaults live in the `FPSTHROTTLE` config node and can be changed with ModuleManager. On/off levers take `fromState` in their `LEVER` node.
