# Platform team access and notifications

Platform Identity owns team records, role definitions, invitations, MFA and notification state. The restaurant identity database remains independent. Commercial and AI events are read from their existing durable audit and budget records. The notification feed applies the current platform permissions on every read and keeps personal read and archive states in Platform Identity.

## Explicit assignment

The existing roles and their grants are preserved. Grant a team role to an existing active account with the offline command after applying the Platform Identity migrations on the intended database:

```sh
dotnet RestaurantOrdering.Api.dll --grant-platform-team-role <platform-account-id> PlatformTeamOperator
```

| Role | Capabilities |
| --- | --- |
| PlatformTeamReader | Platform accounts, roles and role memberships |
| PlatformTeamOperator | Reader capabilities plus account management, session revocation, role management and account audit |
| PlatformNotificationReader | Notification center, counter and personal preferences |

Team roles, the owner role and system role definitions are protected. An actor cannot edit their own assignment or authorize an operation using a grant they do not hold. Delegation never creates team or role administration privileges. Editing memberships and roles revokes affected sessions. Use the existing offline AI and finance role commands for grants reserved to those operational functions.

## Account setup and MFA

Set the trusted HTTPS platform origin in `PlatformJwt:PublicOrigin`. Operators can issue a one-time link through a secure channel or queue an email while SMTP is configured. The capability is in a URL fragment and expires after 30 minutes. A replacement link invalidates its predecessor. Email invitation payloads are encrypted with ASP.NET Data Protection and removed from the queue after relay acceptance, expiry or retry exhaustion. The invitation capability is hashed for redemption. A successful emailed invitation verifies the delivered address.

Enroll administrators in TOTP from Account security before enforcing a policy. Set `PlatformJwt:MfaRequiredRoles` only after validating enrollment and retaining recovery codes for the affected accounts, including the owner if selected. Changing MFA requires the current password and a fresh authenticator code for confirmation or management. Recovery codes can sign in once and are stored as hashes. Store the existing Data Protection key ring durably and protect access to its backups. The production client-certificate boundary continues to apply.

## Worker and SMTP

Enable `PlatformNotifications:WorkerEnabled` to process reminders, mail invitations and opted-in event email. Set `SubscriptionReminderDays` and `InvoiceReminderDays` only after choosing the business lead times. Without those lead times the worker still detects terms that ended and overdue invoices within the feed window. `PollSeconds`, `RetrySeconds` and `MaxAttempts` control the worker. Configure `SmtpHost`, `SmtpPort`, `FromAddress`, and relay credentials in secure deployment settings. TLS is the default. The only insecure relay hosts accepted are loopback or the isolated Mailpit service. Use Mailpit with synthetic addresses and no outbound relay for tests.

Existing accounts do not opt into email automatically. Personal email requires a verified address and applies to new events after opt-in. SMTP acceptance means the relay accepted the message. The job key and lease prevent simultaneous attempts. An interrupted delivery may be retried after the lease, and SMTP can accept a duplicate if the process exits after relay acceptance and before recording the result. Keep reminder and retry settings identical across platform replicas.

Apply migrations before starting the replicas. On SQL Server, the restaurant role initializer serializes its startup transaction with a database-scoped application lock. Role initialization failure stops startup.

Configure both `AiFailureThreshold` and `AiFailureWindowMinutes` to enable repeated-provider-failure alerts. Budget threshold, blocked and reconciliation events come from the existing budget service even when repeated-failure alerts are disabled.

The online feed covers the latest 30 days. Durable source audit records and delivery state retain their existing database lifetime. Review operational data retention and capacity before assigning a larger tenant population.
