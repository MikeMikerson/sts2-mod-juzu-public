# isJuzu

Juzu Bracelet flashes, on the relic bar and enlarged at the center of the screen, after you enter a question-mark room if that room's own random draw would have picked a fight that the bracelet removed. The number on the relic counts those fights. On game v0.114 and later the bracelet removes monsters and elites; on v0.111 it removes monsters only, so an elite there is a real fight and is not counted. It uses the same counter as Pen Nib and starts at zero when you obtain Juzu or first enable the mod in an existing run.

Continuing a saved room restores its count without flashing again. The comparison uses the odds at the moment you enter the room. A naturally peaceful roll, a scripted room, an event forced by Golden Compass or Lantern Key, or a fight already excluded by the Dowsing quest (v0.114 and later) earns no activation. If another mod supplies an unfamiliar room filter, the tracker skips the count for that roll.

Counts are stored locally in the active profile's JuzuTracker folder, separately for singleplayer and co-op. When multiple bracelets cover the same fight, the first eligible bracelet in the game's hook order receives the count.

## License

MIT. See `LICENSE`.
