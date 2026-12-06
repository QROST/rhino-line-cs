# Security

Do not post credentials, license keys, private documents or map files in public issues.

For a security-sensitive finding, use GitHub's private **Report a vulnerability** option if it is available on this repository. If it is unavailable, open a minimal issue requesting a private reporting channel without disclosing exploit details. No support email is advertised here.

Include the affected package or source version, the impact and a minimal sanitized reproduction. Do not probe machines or Rhino installations you do not own or have permission to test.

Scope notes. The game is offline: the plug-in makes no network requests. Among the repository's own scripts, only `scripts/fetch_maps.py` uses the network: it downloads two pinned map files over HTTPS from third-party mirrors and rejects any file whose size or SHA-256 differs. Map files are read by a bounds-checked importer, but a malformed map is still untrusted input, so reports about `MapCompiler` are welcome. The host runner starts a dedicated Rhino process and only runs while the desktop is unlocked.

For ordinary reproducible bugs, use [GitHub Issues](../../issues). Preview packages receive fixes as new versions; old versions may not be patched.
