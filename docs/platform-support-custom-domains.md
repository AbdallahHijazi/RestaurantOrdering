# Platform support and custom domains

## Grant access

Platform Identity and Restaurant Identity remain independent. Existing accounts keep their existing roles. On an intended deployment, explicitly assign a reserved role with the existing offline command, for example:

```sh
dotnet RestaurantOrdering.Api.dll --grant-platform-team-role <platform-account-id> PlatformSupportManager
```

| Role | Capabilities |
| --- | --- |
| PlatformSupportAgent | `platform.support.read`, `platform.support.write` |
| PlatformSupportManager | Agent capabilities plus `platform.support.assign` and `platform.support.configure` |
| PlatformDomainOperator | `platform.domains.read`, `platform.domains.write`, `platform.domains.verify` |
| PlatformDomainPublisher | `platform.domains.read`, `platform.domains.publish`, `platform.domains.configure` |

The restaurant console uses the existing owner policy and validates ownership at the service boundary. A ticket without a restaurant is accessible to authorized platform operators. The restaurant response contains public replies and attachments attributed to its ticket. Internal notes and staff identities are omitted.

## Support operations

Use **Support** in the respective console. Set the first-response and resolution targets per category in minutes only after policy approval. Reports count tickets by creation time over a UTC half-open interval. A missing first reply or solution is excluded from that timing sample and displayed as missing. First-response timing uses elapsed time from creation. Resolution timing subtracts periods spent waiting for the customer. Reopening retains the original creation and first-reply time and clears the current resolution and closure times. These metrics are internal.

The existing notification center and SMTP worker consume durable support entries and scheduled notices. A recipient needs both notification and support read permissions and must enable support notices. Email also requires the existing verified address and opt-in. Set `PlatformNotifications:SupportWarningMinutes` to enable advance reminders. Internal note text is excluded from notifications. Private attachments are UTF-8 text only, up to 128 KiB per file and five files per ticket. They are stored in SQL rather than public uploads, and downloads require authorization. There is no malware scanner.

## Custom domains

Set `Domains:PlanLimits:<plan-id>` to the approved count per plan. Missing configuration denies enrollment. A suspended or expired subscription, disabled commercial account or inactive restaurant makes an existing domain unavailable. A downgrade below the number of registered names disables serving those domains until the quota is met. Domain removal retains ownership history and reserves the canonical name. Reassignment requires a separate controlled procedure, as a cross-restaurant transfer is deliberately absent from the UI.

Configure a trusted HTTPS DNS JSON resolver in `Domains:Resolver`. Use a resolver under operational control that returns DNS response code `Status` and records in `Answer`. Set `Domains:CnameTarget` to the DNS target for the public menu edge. Enable `Domains:AllowTestHosts` only for isolated tests. Add any additional platform names to `Domains:ReservedHosts`. Enter a domain, publish the displayed TXT value at its exact verification name and add the CNAME to the edge. A TXT match proves ownership only. An apex setup requires provider-level support for an equivalent routing record and is outside this CNAME workflow.

The gateway deployment owns private certificate keys and its configuration. Copy the exact-host Nginx template from [the custom domain example](../deploy/custom-domains/menu.conf.example) to an operator-controlled directory and set `CUSTOM_DOMAIN_CONFIG_DIRECTORY` to its absolute path. Mount the matching certificate and key read-only through `TLS_DIRECTORY`. Append only the exact domain to `ADDITIONAL_MENU_HOSTS`, prefixed by a semicolon. Deploy the config only after running `nginx -t`. Probe the hostname and certificate externally on the intended edge before adding the canonical host and verified certificate expiration to `Domains:EdgeCertificates`. The app uses that deployment-owned attestation independently of the ownership and routing DNS checks.

After refreshing verification, activate the domain in Platform Admin. Requests resolve only through the trusted gateway. A scoped Nginx subrequest checks the menu slug and the backend checks restaurant scope again for menu, tables, orders and uploads. The primary platform URL continues to work independently. To roll back a deployment, remove the exact host from the gateway and certificate attestation, validate the prior config and reload the gateway. No ACME issuer or public certificate renewal is provisioned by this module.

## Database rollout

Apply the support and domains migration to the restaurant/application database and the support notification preference migration to Platform Identity through the existing deployment migration command. The new tables use relationships within the application database, and store platform actor or assignee IDs by value. Exercise rollback on isolated backups before a production rollout. No operating database migration is part of development verification.
