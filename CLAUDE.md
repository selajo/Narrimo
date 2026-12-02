# Narrimo – Hinweise für Claude

- Neue Funktion oder auf dem Gerät gefundener Bug → passenden Testfall in [docs/testplan.md](docs/testplan.md) ergänzen, im selben Commit.
- Vor jedem Release läuft der Skill `release-test` (`/release-test`): kompletter Testplan auf dem Gerät gegen die Release-APK, Bugs beheben, Bericht in `docs/release-tests/`.
