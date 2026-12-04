# Third-party notices

Veneer is MIT licensed (see `LICENSE`). It ships the following third-party work under its own license.

## Nunito

- Files: `src/Veneer.App/Fonts/Nunito-Regular.ttf`, `src/Veneer.App/Fonts/Nunito-SemiBold.ttf` (embedded in
  `Veneer.App.exe`); license next to the executable as `Fonts/Nunito-OFL.txt`.
- Copyright 2014 The Nunito Project Authors (https://github.com/googlefonts/nunito).
- License: SIL Open Font License, Version 1.1 (`src/Veneer.App/Fonts/OFL.txt`). No Reserved Font Name.
- Modification: the Regular (400) and SemiBold (600) static instances were cut from the official variable font
  (`fonts/variable/Nunito[wght].ttf`, commit `8c6a9bb9732545b9ed53f29ec5e1ab0ff53c4e6f`) with fontTools, by
  `tools/fonts/make-nunito.ps1`.
