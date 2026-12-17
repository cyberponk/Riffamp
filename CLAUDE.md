
<!-- repo-versioning -->
## Versioning

This project uses the `repo-versioning` skill (config: `.versioning.json`).
- Every build goes through the skill's `version.py build`, which bumps the patch version.
- When asked to commit, use the skill's release flow (minor bump, release folder,
  changelog, git commit and tag) instead of a plain `git commit`.
