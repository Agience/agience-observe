# Agent brief: agience-observe

Read this before changing anything here. [CONTRIBUTING.md](CONTRIBUTING.md) is the same guide for
people.

## What this repository is

Observe holds what an operator installs and runs: the installers (`package/install`), the desktop
host (`package/hosts/desktop`), the Windows tray app (`package/manager`, C#), the seed corpora, the
backup and restore procedure ([BACKUP.md](BACKUP.md)) and the bundle builder (`build_bundles.py`).
[README.md](README.md) says how a node is installed.

## Run the tests

No keys, accounts or services are needed.

```bash
python -m venv .venv && . .venv/bin/activate    # Windows: py -m venv .venv; .venv\Scripts\activate
pip install -e 'package/hosts/desktop[dev]'
python -m pytest -q
```

The tray app's tests need Windows and the .NET SDK:
`dotnet test package/manager/tests/Agience.Manager.Tests`.

## Where the design lives

The specification is in [agience-pharos](https://github.com/Agience/agience-pharos):

- `design/architecture.md` and `design/components.md`: what each part of Agience is for.
- `design/local-first-shard.md`: a node on a person's own machine.
- `features/peering-a-local-shard-with-a-hosted-shard.md`: how a local node and a hosted one stay
  in line.

A change that disagrees with the design changes the design document in the same pull request, or
says why the design is wrong.

## Rules for a change

- A fix comes with a test that fails before it and passes after.
- Prefer removing or generalizing the code that failed over adding a special case for one input.
- The installer (`package/install/cli`) uses the standard library only: it runs before there is an
  environment to install into.
- `build_bundles.py` holds no copy of the bundling logic; a change to how a bundle is made belongs
  in the producer it loads.
- Docstrings and comments say what the code does now, not how it got there.
- Plain language and short sentences, in code, docs and commit messages.
- No secrets, keys, tokens, email addresses, host names or personal data in code, tests, fixtures
  or logs. Tests use generated keys and made-up names.
- Sign off each commit (`git commit -s`) for the [DCO](https://developercertificate.org/), and sign
  the CLA ([CLA.md](CLA.md)): the project is dual-licensed.
