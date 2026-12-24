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

## .NET runtime and Windows projections

- Files: the release zip is self-contained, so it holds the .NET runtime and the Windows Desktop runtime (WPF).
- Copyright (c) .NET Foundation and Contributors. License: MIT. The license files of the exact packages in the zip, and
  their own third-party notices, are in its `licenses` folder.
- `Microsoft.Windows.SDK.NET.dll` and `WinRT.Runtime.dll` come from the package `Microsoft.Windows.SDK.NET.Ref`:
  © Microsoft Corporation, license at https://aka.ms/WinSDKLicenseURL.

## FluidWin (glass demo)

- Files: `src/Veneer.Interop.Lens/Lens.hlsl` (the lens' curve, rainbow, light and shadow) and
  `src/Veneer.Core/Glass/GlassMotion.cs` (the spring of a moved card).
- Source: the glass demo "curva dolce" of FluidWin (https://github.com/clooudfn/FluidWin), used with its author's
  agreement.
- Modification: ported to Veneer's own capture and windows; one plate per window, sides that can have no rim.
- License: MIT.

```
MIT License

Copyright (c) 2026 Clooudy

Permission is hereby granted, free of charge, to any person obtaining a copy
of this software and associated documentation files (the "Software"), to deal
in the Software without restriction, including without limitation the rights
to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
copies of the Software, and to permit persons to whom the Software is
furnished to do so, subject to the following conditions:

The above copyright notice and this permission notice shall be included in all
copies or substantial portions of the Software.

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE
SOFTWARE.
```
