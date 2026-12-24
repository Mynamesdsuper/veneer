# Developer tools

Helper tools for theme authors and developers, such as converting an SVG icon set to PNG for a local
theme. Tools here are never used by the theme loader, and they must never write into the repository (the git-ignored
`artifacts/` folder excepted).

- `theme-art/make-art.ps1`: draws the original wallpapers and logo of a bundled theme into
  `themes/<theme>/assets` (`pwsh -File tools/theme-art/make-art.ps1 -Theme aqua`, or `-Theme strip`).
- `app-icon/make-icon.ps1`: packs the logo pictures that the app draws (self-test `logo`) into `src/Veneer.App/veneer.ico`
  (usage at the top of the script).
- `svg-icons`: converts the SVG icons named in an exe → svg map into 256 px PNGs for a theme's `iconFolder`
  (`dotnet run --project tools/svg-icons -- <map.json> <svg folder> <output folder>`). See
  `svg-icons/icon-map.example.json`. It refuses an output folder inside any git repository, SVGs under a `links`
  folder, links and paths that leave the SVG folder. Missing or broken icons are listed and skipped (exit code 1).
- `perf`: measures a Veneer run from outside: CPU, memory, handles, GDI and USER objects, once a second. See
  [perf/README.md](perf/README.md). Output goes to `artifacts/perf/` (ignored by git) or `--out`.
- `release-signing`: the release key and the `.sig` files that let Veneer install a release by itself (see the
  2026-12-04 entry in `docs/decisions.md`). Once: `dotnet run --project tools/release-signing -- keygen` writes the
  password-protected private key to `%USERPROFILE%\.veneer\release-key.pem` (never inside a git repository) and prints the
  public key for `UpdateSignature.PublicKey`. Keep a copy of the file and the password somewhere safe. For each release,
  after the Release workflow made the draft: `pwsh -File tools/release-signing/sign-release.ps1 vX.Y.Z` downloads the
  zip, checks its `.sha256`, signs it and uploads the `.sig`; then publish the draft.
