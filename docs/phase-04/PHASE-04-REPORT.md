# Phase 04 implementation and qualification

Phase 04 adds Persian RTL assessments, seasonal profile status, visits and follow-up, and talents to the Phase 3B enrollment model. The [source and print contract](SOURCE-MODEL-MAP.md) covers field provenance and pagination for Phase 6. The [decision register](DECISION-REGISTER.md) records the approved scope and outstanding decisions.

The four new record sections have independently grantable view and edit permissions. Editing requires both grants and student access. Talent catalog changes are Owner-only. Records of closed years remain read-only during enrollment correction. Promotion creates no Phase 04 records. Identifier and annual sensitive-value permissions still apply.

## Evidence

Local `main` and the remote main ref were verified at `dccd7b7d4b6d50c712bcb4f41187ab36a969993f`. GitHub reported PR #6 merged at `3a4c2873334af584e94f931cd7a62bb6af2bee0a` and PR #7 merged at `dccd7b7d4b6d50c712bcb4f41187ab36a969993f`. [PR #6 qualification](https://github.com/OAR-NOVA-Games/ParvNegar/actions/runs/48613348581), [PR #6 postmerge](https://github.com/OAR-NOVA-Games/ParvNegar/actions/runs/48619973919), [PR #7 CI](https://github.com/OAR-NOVA-Games/ParvNegar/actions/runs/48620572809), [PR #7 postmerge](https://github.com/OAR-NOVA-Games/ParvNegar/actions/runs/48620873180).

| Check | Result | Local evidence under `artifacts/logs/` |
|---|---|---|
| Initial locked restore attempts | Failed twice at restore with NU1900. The service index subsequently responded after setting the SOCKS5 proxy scheme for .NET. A strict restore probe downloaded the NuGet advisory snapshot with zero warnings. | `p4-final-build.log`, `p4-final-build-retry.log`, `p4-strict-audit-probe.log` |
| Clean locked build | Exit 0 on all four Release targets with zero warnings, from code and workflow commit `0e313283507cec0d9d80b200cb9def8e1c57e295`. | `p4-strict-clean.log`, `p4-strict-build.log` |
| Unfiltered `test.ps1 -NoBuild` on strict outputs | Exit 0, 24 project runs. Modern x64 528, Modern x86 528, Legacy x64 525, Legacy x86 525. Zero failed or skipped. | `p4-strict-test.log`, TRX files in `artifacts/test-results/` |
| Cross-edition on strict outputs | Exit 0. All 16 producer–consumer pairs passed direct read and backup checks. All licensing and generation checks passed, including rotation, transfer and both dual-key completion paths. The synthetic run used a short data root. | `p4-strict-interop.log`, `p4-strict-interop.tsv` |
| Focused Modern x64 student-record suite on existing outputs | 18 passed, 0 failed. | `p4-existing-record-tests.log` |
| CI mapping and hygiene self-tests | 85 mapping cases and 28 hygiene cases passed. Source hygiene and issuer isolation passed. | Windows PowerShell 5.1 |
| Real Phase 3B and Phase 3A binaries, Modern x64 and Legacy x86 | All four runs exited 0. Populated schema 4 and schema 3 migrated to 5. Each earlier binary refused sign-in and rotation afterward, and all 10 protected files per case stayed byte-identical. Ambiguous pre-upgrade generations completed with both recovery keys before migration. | `p4-strict-upgrade-phase3b-*.log`, `p4-strict-upgrade-phase3a-*.log` |
| Phase 2 binary refusal | Exit 0. Four downgrade tests on each of the four builds passed. | `p4-strict-downgrade.log` |
| Dependency audit, issuer isolation and native imports | Completed with exit 0. NuGet reported no vulnerable packages from the configured sources. The native import scan reported zero known Windows 7 import blockers. | `p4-strict-vulnerabilities.log`, local issuer and import checks |
| UI smoke on Windows 11 | Earlier Modern x64 and Legacy x86 short-path runs passed both Light/Dark flows, including narrow windows, simulated 150% scaling and ambiguous-generation recovery. | `p4-ui-x64.log`, `p4-ui-x86.log` |
| WPF focus and control probe on Windows 11 | Modern x64 and Legacy x86 both exited 0 in a detached checkout of the qualified code with an additional smoke-driver step. WPF forward and reverse Tab traversal, disabled assessment cells, focus into the remark, and the selected ComboBox item and popup passed in both themes. The instrumented smoke runs also passed the full and ambiguous-generation flows. | `p4-keyboard-modern-x64.log`, `p4-keyboard-legacy-x86.log` |
| Legacy x86 long-path UI smoke | Failed at rotation preparation. Phase 04 record steps completed before the failure. | `p4-ui-x86-long.log` |

Synthetic assessment captures are available for both builds and themes. The focus probe used WPF traversal APIs. Manual keyboard use, physical DPI and screen reader behavior remain unqualified. [Modern x64 Light](screenshots/modern-x64-assessment-light.png), [Modern x64 Dark](screenshots/modern-x64-assessment-dark.png), [Legacy x86 Light](screenshots/legacy-x86-assessment-light.png), [Legacy x86 Dark](screenshots/legacy-x86-assessment-dark.png).

## CI

The CI commit retains major-version references and updates three actions to Node 24 releases. Workflow permissions, qualification routing and artifact retention carry forward. The Node 24 runner floor is v2.327.1. The workflow uses GitHub-hosted Linux and Windows runners. [Checkout v7](https://github.com/actions/checkout/releases/tag/v7.0.0), [setup-dotnet v6](https://github.com/actions/setup-dotnet/releases/tag/v6.0.0), [upload-artifact v7](https://github.com/actions/upload-artifact/releases/tag/v7.0.0), [runner v2.327.1](https://github.com/actions/runner/releases/tag/v2.327.1).

The Phase 04 CI plan uses one full qualification run after local qualification, with the update carried as a focused commit. The CI-2 historical planning estimate is about 22 Linux-minute equivalents for a full run, plus about 2 for each Linux-only run. Before Phase 04 CI, 27 December runs had used approximately 54 Linux and 164 Windows job minutes, or 327 Linux-minute equivalents when rounding each job up. This exceeds the 200 planning target and 300 warning threshold. Standard GitHub-hosted runner compute for this public repository is free. [GitHub Actions billing](https://docs.github.com/en/billing/concepts/product-billing/github-actions).

## Release status

Legacy x86 rotation remains a release blocker under the .NET Framework path limit. Claude traced the temporary filename overflow to data roots longer than 104 characters on the observed path layout without long-path support. The long-path run exited 3, while the short-path run exited 0. Changes to the security file paths require platform qualification.

Hosted qualification, exact-head merge verification and postmerge CI are tracked on the Phase 04 pull request. Windows 7, Windows 8.1, Windows 10, native 32-bit Windows, the 2 GB dual-core target, multiple Windows accounts, real suspend or lock, and power loss remain unqualified. Phase 5 requires separate owner authorization.
