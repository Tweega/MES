# CLAUDE.md

Before changing anything, read **[HANDOVER.md](HANDOVER.md)**: architecture, enforced rules, gotchas and how this user
likes to work. `README.md` describes the features from the user's side.

Essentials:

- F# / .NET 10 / Falco 5 web app simulating an MES for a **fictitious** drug (Veltrazine). Keep everything fictitious.
- Run from `src/App`: `$env:ASPNETCORE_URLS = "http://localhost:5077"; dotnet run` (`--urls` is ignored; port 5000 is taken).
- A running server locks `bin/.../App.dll`; stop it before `dotnet build`. Stop any server you start when done.
- Keep the build warning-free. Warnings FS3221 / FS0020 mean nodes or values are being silently dropped.
- All state changes go through `Store.transact`. New persisted record fields must be `option` (or bump `Snapshot.Version`).
- Commit only when the user asks.
