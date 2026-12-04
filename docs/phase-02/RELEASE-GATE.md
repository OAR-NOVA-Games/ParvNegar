# Commercial release gate

Added by the Phase 2 review follow-up (2026-11-29). No production signing key exists. No production license may be issued. No customer installer may be published. This document defines the gate that a future commercial artifact must pass. It does not authorize a release.

**Owner decision O-KEY-DEFER (2026-11-30):** the production signing-key ceremony is deferred until commercial-release preparation. No production key, production license or production trust anchor is authorized in Phase 2. ParvNegar and YariZan signing keys stay independent. The gate below stays fail-closed.

## 1. Build profiles

| Profile | How it is built | Trust anchors | Distributable to customers |
|---|---|---|---|
| Development (default) | `build.ps1` | `Config/trust/Development.json` (`pn-dev-*`) | **No.** Internal testing only. The header shows «نسخه توسعه؛ فقط برای آزمایش و بدون داده واقعی دانش‌آموزان». |
| Compatibility kit | `tools/Build-CompatKit.ps1` | Development | **No.** Internal qualification on old Windows. |
| Production without an anchor | `-p:ParvTrustProfile=Production` | `Production.json`, currently empty | **No.** Every license fails (`UnknownKey`): fail-closed. Used only to test that behaviour. |
| Commercial release | `-p:ParvTrustProfile=Production -p:ParvCommercialRelease=true` | `Production.json` with at least one approved `pn-prod-*` key | Only after this gate **and** separate owner approval. |

## 2. Gate, part 1: at build time (MSBuild target `ParvCommercialReleaseGate`)

`-p:ParvCommercialRelease=true` fails the build unless all of these hold:
- the trust profile is `Production`;
- the configuration is `Release`;
- `Production.json` contains at least one `pn-prod-` key;
- `Production.json` contains no `pn-dev-` or `pn-test-` key.

Evidence (2026-11-29, net48 x86): with the current empty `Production.json` the build stops with
`Commercial release blocked: no approved production trust anchor (owner key ceremony, SIGNING-KEY-CUSTODY.md).`

A Production-profile build also defines `PARV_PRODUCTION`. That symbol removes the `--smoke` evidence harness from the startup decision path, so a production binary can never enter a smoke or test flow.

## 3. Gate, part 2: on the exact output that is shipped (`tools/check-release-profile.ps1 -OutputDir <folder>`)

The script fails when any of these is true:
- the main assembly is not the Production profile;
- the embedded anchors are not the production set, contain no `pn-prod-` key, or contain a development or test key;
- one of these is present: the issuer, the developer tool, the fault host, xunit or test-platform assemblies, `*.pnsk`, `*.pem`, `*.pfx`, `*.p12`, `*.key`, provisioning files, or bootstrap text files;
- a JSON, text, config or XML file contains private-key material;
- the product identity (`ParvNegar`, `OAR NOVA Games Studio`) is missing.

Development and compatibility outputs are **expected to fail** this check. That failure is the label that marks them as non-production.

## 4. Gate, part 3: checks that are already mandatory

These gates run in addition to §2 and §3:
- `tools/check-issuer-isolation.ps1`: no issuer or key in customer outputs; anchor sets separated by profile;
- `tools/check-repo-hygiene.ps1`;
- `tools/check-native-imports.py`;
- the full four-combination test suite;
- the old-Windows qualification (PLATFORM-MATRIX). Windows 7 SP1, 8.1 and 10 stay NOT RUN until real runtime evidence exists.

## 5. Still blocked (owner actions)

1. **O-KEY-CER:** the production key ceremony (SIGNING-KEY-CUSTODY §4).
2. **O-PROD-ANCHOR:** enrol the production public key in `Production.json`, in a separate reviewed commit.
3. Old-Windows qualification on real machines.
4. Owner approval of the release itself.

ParvNegar and YariZan keep independent trust roots. No YariZan key may appear in any ParvNegar anchor file. The isolation gate checks the `pn-` prefix rules.
