# Contributing to Proofmark

Thank you for your interest in contributing to **Proofmark**! We welcome bug reports, feature suggestions, documentation improvements, and code contributions.

---

## Code of Conduct

All contributors and maintainers are expected to follow the [Code of Conduct](CODE_OF_CONDUCT.md) in all interactions.

---

## Development Workflow

We follow a strict, modern GitHub workflow across our repositories:

1. **Fork or Branch**:
   - Create a feature or bugfix branch using clear naming:
     - `feat/<feature-name>`
     - `fix/<bug-description>`
     - `docs/<doc-update>`
     - `chore/<maintenance-task>`

2. **Linear History & Rebase**:
   - We enforce a strictly linear history on `main`.
   - Before opening a PR or marking it ready for review, rebase your branch on latest `main`:
     ```bash
     git fetch origin
     git rebase origin/main
     ```

3. **Code Quality & Testing**:
   - Ensure your code passes all local linting, type checks, and automated tests.
   - For .NET projects, restore Paket first: `Directory.Build.props` imports the shared build files it restores.
     ```bash
     dotnet tool restore && dotnet paket restore
     dotnet run paket-files/build/github.com/rtkelly-labs/foundations/dotnet/scripts/git-restore.cs -- --manifest git-pins.json
     dotnet build Proofmark.slnx --configuration Release
     dotnet test --project tests/Proofmark.Cel.Tests/Proofmark.Cel.Tests.csproj --configuration Release
     dotnet format Proofmark.slnx --no-restore --verify-no-changes
     dotnet run eng/build.cs -- --target=AotSmoke
     dotnet run eng/build.cs -- --target=TestPacked
     ```
   - After Paket restore, run the Foundations formatter from the repository root with Node.js 22+ and npm.
     Use `--write` to fix tracked files or `--check` to reproduce CI. Git attributes exclude generated files,
     regression inputs and snapshots.
     ```bash
     tool=paket-files/build/github.com/rtkelly-labs/foundations/.github/actions/format
     npm ci --prefix "$tool" --ignore-scripts --no-audit --no-fund
     node "$tool/format.mjs" --write
     ```
   - The `eng/build.cs` targets run on net10.0, so they need the .NET 10 runtime next to the .NET 11 SDK.
   - Coverage must stay at 100% line and branch; [AGENTS.md](AGENTS.md) has the command CI runs.

4. **Pull Requests**:
   - Fill out the PR template completely with linked issues and verification steps.
   - All pull requests are merged exclusively via **Squash and Merge**.

---

## Reporting Issues

- **Bug Reports**: Please use the [Bug Report](.github/ISSUE_TEMPLATE/bug_report.yml) form. Provide exact reproduction steps and system versions.
- **Feature Requests**: Please use the [Feature Request](.github/ISSUE_TEMPLATE/feature_request.yml) form.

Thank you for helping make Proofmark better!
