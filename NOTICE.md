# Notices and credits

**Kirov Cartographer** (by Nyx Systems; formerly Nyx MapForge): Red Alert 2 / Yuri's Revenge map generator and editor
Copyright (C) 2026 Marios Giakalaras (Nyx Systems)

This program is free software: you can redistribute it and/or modify it under the terms of the
GNU General Public License as published by the Free Software Foundation, either version 3 of the
License, or (at your option) any later version. See `LICENSE`.

## C&C World-Altering Editor (WAE)

Parts of Kirov Cartographer are based on, or ported from, the **C&C World-Altering Editor**:

- Copyright (C) Rami "Rampastring" Pasanen and WAE contributors
- https://github.com/CnCNet/WorldAlteringEditor (fork used: https://github.com/mgiakalaras/WorldAlteringEditor)
- Licensed under the GNU General Public License, version 3 or later

What comes from WAE:
- TMP terrain tile and SHP sprite parsing (`src/KirovCartographer.Core/Graphics/Formats.cs`)
- Theater graphics rules: tile file naming and variants, palettes per object type, NewTheater
  letters, RA2/YR theater configuration (`src/KirovCartographer.Core/Graphics/TheaterGraphics.cs`)
- Object draw positions and offsets, shadow frames, building animations (`src/KirovCartographer.Core/Graphics/MapRenderer.cs`)
- Voxel model parsing (VXL/HVA/VPL), normal tables, camera and Blinn-Phong lighting model
  (`src/KirovCartographer.Core/Graphics/Voxels.cs`, `VoxelNormals.cs`). WAE's VXL/HVA/VPL readers are themselves based on the
  CNCMaps Renderer by Frank Razenberg (zzattack), https://github.com/zzattack/ccmaps-net
- Automatic ground transitions (LAT): transition rule and ground/connect-to tile sets (`src/KirovCartographer.Core/Generation/LatSystem.cs`)
- Ground height with slope tiles: the corner-height table and slope selection from WAE's `CornerHeightField`
  (`src/KirovCartographer.Core/Generation/HeightField.cs`)
- Cliffs: WAE's connected-tile planner and tile model, ported with minimal changes
  (`src/KirovCartographer.Core/Cliffs/ConnectedTilePlanner.cs`, `ConnectedTileType.cs`, helpers in `WaeCompat.cs`), and the
  Yuri's Revenge connected-tile definitions `ConnectedTileDrawer.ini` from the CnCNet Yuri's Revenge distribution of WAE
  (`src/KirovCartographer.Core/Cliffs/ConnectedTileDrawer.ini`, embedded)
- Roads: laid by the same WAE connected-tile planner with the road definitions (DirtRoads, SnowDirtRoads,
  SmallPavedRoads, PavedRoads) from the same Yuri's Revenge `ConnectedTileDrawer.ini` (`src/KirovCartographer.Core/Cliffs/RoadBuilder.cs`)
- Low bridges: the piece layout of WAE's `PlaceBridgeMutation` and the bridge overlay names from the Yuri's Revenge
  `Bridges.ini` of the CnCNet distribution of WAE (`src/KirovCartographer.Core/Generation/BridgeBuilder.cs`)

Thank you to Rampastring and everyone who has worked on WAE.

## Game content

Command & Conquer, Red Alert 2 and Yuri's Revenge are trademarks of Electronic Arts Inc. Kirov Cartographer is an
unofficial fan tool, not made or endorsed by Electronic Arts, and a free non-commercial project.

The app icon and logo (`src/KirovCartographer.App/Assets/`) are built around a Kirov airship render
(`kirov-reference.jpg`): "Aircraft" by **Iakov Aizenberg** (Blender 2.0 course graduate; made with Blender and
Substance Painter). That artwork belongs to its author and is not covered by this project's GPL licence.
Kirov Cartographer contains no game art. It reads graphics and rules from your own copy of the game,
and only reads them: game files are never changed.
