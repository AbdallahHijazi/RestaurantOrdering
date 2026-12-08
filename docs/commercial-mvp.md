# Commercial MVP operations

The platform routes are /admin/restaurants, /admin/customers, /admin/plans and /admin/subscriptions. Their API uses PlatformBearer. Restaurant sign-in and the public menu and order APIs still use the existing restaurant boundary.

## Rollout

The additive ApplicationDbContext migration creates six commercial tables and inserts editable starting plans. It does not link existing restaurants or touch their orders, users or translations. Review and apply it using the restaurant database migration pipeline. The Platform Identity database has no new schema. Enable Commercial__Enabled only after the restaurant migration is deployed on every instance. A disabled flag keeps existing restaurants and the old Dashboard fallback working during rollout. Once commercial contracts are sold, keep the flag enabled on every live instance that handles orders or runs the translation worker.

Set a restaurant-web-origin meta tag in the deployed Platform Admin index if the Restaurant Web uses a different production origin. The local default is http://localhost:4200. Production must serve the owner access page and its API over HTTPS and persist/share the ASP.NET Data Protection key ring across replicas.

A legacy tenant stays outside subscription admission until a Platform Owner explicitly enrolls it. Enrollment makes the subscription check effective immediately. Schedule it with the operator and create the first subscription during the same onboarding window. There is no automatic enrollment, no deletion and no automatic charge. Restaurant owners keep access to their own console and existing orders while a subscription is suspended or expired. A public menu remains readable while the restaurant is enabled. A disabled restaurant is unpublished. Existing order idempotency replays remain valid before the entitlement check when the restaurant is still enabled.

## Commercial controls

Dates use UTC calendar days; the end date is exclusive. Draft, suspended, cancelled, expired and future contracts cannot accept new orders or initiate OpenAI dispatch. On a valid contract, the Online Orders and AI Translation features can be enabled independently. The optional OpenAI monthly dispatch count includes dispatched generation and evaluation, including attempts with unknown costs, and is checked under the existing SQL budget lock. The independent AI Operations spending policies continue to apply. The Azure Translator legacy service does not participate in the OpenAI usage ledger; do not market its usage as covered by this cap.

Subscription terms are copied from the plan at purchase. Catalog edits and ordinary renewal preserve purchased terms; an explicit plan change records new terms and history. Adjustments are immediate. No automatic proration, payment-provider integration or automatic renewal is enabled. Enterprise accepts an agreed explicit contract price. Manual payment references are normalized and unique per subscription. Repeating the same payment returns the existing record. An altered repetition returns a conflict. Collected revenue is grouped by payment currency. MRR includes active paid-term subscriptions, excludes trials, and converts annual prices to a monthly equivalent within each currency.

## Access

PlatformOwner permissions cover all commercial actions. PlatformAdministrator can manage customers and restaurants but cannot access plan administration, subscriptions, financial writes or ownership credential handoff. No commercial permissions are assigned to other roles. The payment permission is independent from subscription mutation. Commercial subjects and audit are stored alongside restaurant Identity so that restaurant creation, account linking and audit commit atomically. Platform actors are recorded by GUID from the authenticated PlatformBearer profile and are not stored as restaurant identities.

New restaurant owners have no initial password. An authorized platform operator issues a code from the restaurant detail and transfers the code and owner ID through an approved private channel. The owner enters both on /owner-access, without query parameters, and chooses a password. The code expires in 30 minutes. Issuing a new code invalidates old codes and managed owner sessions. Successful redemption replaces the Identity security stamp and prevents reuse. The audit trail excludes code and password values.

