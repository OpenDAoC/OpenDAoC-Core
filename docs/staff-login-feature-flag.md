# Staff login bypass

`FeatureFlagKey.BypassStaffLogin` uses the stable key `bypass-staff-login`.
It is seeded inactive, like the other feature flags.

To allow an account to connect while `staff_login` is enabled, enable the flag's
master switch and add an account grant through the existing feature flag admin
UI or `/admin/feature-flags/bypass-staff-login` API. The existing minimum privilege
rule is also supported. Character grants do not permit login because the account
is evaluated before character selection.

Password login, saved-token login, and session validation return the effective
`bypassStaffLogin` value so the launcher enables Enter Realm for granted accounts.
The game server independently evaluates the cached flag during admission.
Revoking the account grant or disabling the master switch removes the bypass.
Other login restrictions, including `tester_login`, still apply.

This uses the existing `FeatureFlag` and `FeatureFlagAccount` tables. There is no
additional column on `Account`.
