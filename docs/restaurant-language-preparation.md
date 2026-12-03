# Restaurant language preparation

Apply `20261126202705_AddRestaurantLanguagePreparation` before deploying the matching API and translation worker. The migration leaves older enabled locales public. One existing, unique restaurant/locale registration now stores a separate public flag, scheduling times, and the two historical size scan cursors. Translation records and order history retain their existing schema and identities.

Owners can use **Languages** in Translation Management, or the authenticated API under `/api/v1/admin/restaurants/{restaurantId}/locales`.

- `GET /preparations` reads preparation and activation status.
- `POST /{locale}/prepare` registers or restarts a disabled target.
- `POST /{locale}/resume` wakes preparation and explicitly retries eligible failures in place.
- `POST /{locale}/activate` verifies readiness in a transaction. `allowFallback=true` asks for the explicit fallback policy when coverage is incomplete.
- `POST /{locale}/deactivate` hides the target and stops new scheduling. Stored translations, drafts, jobs, and order snapshots remain.

The existing worker periodically handles one eligible locale at a time. Each cycle scans at most 24 historical sizes and schedules at most 24 jobs. At most 48 queued or running jobs per target locale can be scheduled by preparation. The worker uses its existing provider timeouts, lease recovery, retry limits, and backoff. Resuming retains current targets and work already under review. The automatic path requires the worker, the validated publication policy, a generative provider, and the restaurant's ValidatedAutoPublish mode.

Readiness counts one record for the target locale per applicable profile, category, public menu item, or available size. The profile name and each present description or address count as fields of the profile record. Applicable source text must be current. A size originally authored in the target locale counts separately from a translated publication. Preparation first registers historical size identities that have a stable ID. Retired and hidden catalog content is excluded from readiness.

Full activation requires current localized profile fields, completed size enumeration, and complete current coverage. Explicit fallback activation still requires a localized profile, completed size enumeration, no pending or running work, no unscheduled automatic work, and current original text for every outstanding record. Per-field public fallback uses the existing locale order. Stale, blocked and draft translations remain excluded from public display. Deactivation causes workers to discard results that arrive after the target becomes unavailable. A new preparation epoch also prevents an earlier claim from publishing during reactivation.

Usage metering, billing, and subscription quotas remain outside this implementation.
