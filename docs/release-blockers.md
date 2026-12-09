# Release blockers (updated after Phase 5)

1. **Installer executable** not compiled — Windows + Inno Setup required; CI workflow produces it on `windows-latest`.
2. **Windows runtime** (services, ACLs, firewall, SPA hosting, upgrade/uninstall) unverified.
3. **Browser E2E** not executed — no automation environment; UI coverage is build/typecheck only.
4. **Physical devices** — Hikvision firmware and ZKTeco devices remain physically unverified; ZKTeco read-only TCP pull is code-complete, and employee/card/door writes are unsupported.
5. **Access-level apply** still takes employee IDs (selector not implemented).
6. **Licence replacement-preservation test** missing (invalid import path is code-verified but not regression-tested).
7. **PDF manuals** not generated.
8. **macOS launcher** not executed end-to-end.
9. **Offline run with the network disabled** not performed (same-origin and no external assets verified instead).
10. **Restore drill** covered database rows and ciphertext; device-credential decryption after restore depends on the
    external key file and was not re-executed end-to-end.
