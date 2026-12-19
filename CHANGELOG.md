# Changelog

All notable changes to `agience-observe` are recorded here. The format follows
[Keep a Changelog](https://keepachangelog.com/en/1.1.0/).

## [Unreleased]

## [202612.18.1] - 2026-12-18

### Fixed
- A plain `dotnet build` of the manager on a fresh clone builds: the project draws its icon from the brand mark before the compile.

## [202612.12.2] - 2026-12-12

### Changed
- The installer's and the manager's notes state their rules without naming anyone.

## [202612.06.1] - 2026-12-06

### Added

- The manager has a Processes page. It signs in with an API key and lists the processes a supervisor reports in each artifact of kind `process` in one collection, with Start, Stop, Restart and the log for each. A button writes a request artifact, and the row changes when the supervisor writes its status again; the page reads every 15 s while it is shown.

## [202611.29.1] - 2026-11-29

### Changed

- The documentation uses Canadian spelling throughout (`README.md`, `COMMERCIAL_LICENSE.md` and the desktop host, install CLI and manager READMEs), and the manager README describes an incident without naming the machine.

## [202611.18.1] - 2026-11-18

### Changed
- The seed script follows the seed run until it finishes, since a seed now answers `202` at once.

## [202611.12.1] - 2026-11-12

### Fixed

- The installer's `init.py` gives each persona its own keypair and manifest anchor, as `agience-cloud/deploy/init.py` does (the two are byte-identical).

### Changed

- The manager gives an Origin instance its exact redirect URIs (`CLIENT_REDIRECT_URIS`): its own sign-in, passkey and step-up pages. It no longer sets `FRONTEND_URI`, which Origin does not read.

## [2026.10.0] - 2026-10-09

### Changed

- The "Declaration of generative AI use" section of `README.md` now lists one more model version among those used in preparing the work.
