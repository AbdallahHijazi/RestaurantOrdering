# Generative menu translation

The default provider remains `NoOp`. Azure Translator and the legacy `AutoPublish`
setting continue producing review drafts. An authorized deployment can select a
server-managed OpenAI account to generate and assess translations through the
[Responses API](https://developers.openai.com/api/reference/resources/responses/methods/create).

| Environment variable | Purpose |
| --- | --- |
| `TranslationProvider__Provider` | Set to `OpenAI` to opt in to the adapter. |
| `TranslationProvider__OpenAI__Model` | Set a model from the deployment account that supports Responses Structured Outputs. |
| `TranslationProvider__OpenAI__ApiKey` | Inject from the deployment secret store or local user secrets. |
| `TranslationProvider__OpenAI__TimeoutSeconds` | Defaults to 45. Applies to generation and assessment together, below the worker lease. |
| `TranslationProvider__OpenAI__MaxOutputTokens` | Defaults to 1600 per request. Permitted range 256–4096. |
| `TranslationWorker__Enabled` | Enable the existing background worker explicitly. |
| `TranslationProvider__EnableValidatedAutoPublish` | Defaults to false. Exposes the validated publication mode for restaurants to select. |

A restaurant opts in through **Publish after validation** (`ValidatedAutoPublish`).
The global flag, restaurant mode, active job lease, current source version and
enabled target are checked at publication. A system publication has source
`Machine` and no approver ID. Human approvals and manual drafts are protected.
Published history remains in the existing records when the source changes.
Changing settings does not create a historical batch of jobs.

Each job sends only its source fields and applicable restaurant, category and
size labels. The supported source field for a restaurant includes its public
address. Customer orders, contact fields, prices from the catalog, tenant IDs and
credentials are excluded from the prompt. Cuisine data is omitted because the
current domain model does not store a verified cuisine field. JSON inputs are
untrusted, instructions are separate, tools are omitted, and response storage is
disabled through `store: false`. Consult the provider's contractual data controls
before enabling real tenant content.

Generation and assessment have separate schemas and requests. Hard failures in
shape, locale, text safety, numeric values or matched measurements are recorded
without saving the generated content. A second assessment and deterministic
checks route ambiguity, semantic changes and detected allergen/dietary claims to
review. The assessment can share the same model and cannot establish complete
semantic fidelity. Languages, units and food-safety phrases outside the
deterministic checks depend on semantic assessment.

The existing review endpoint defaults to exceptions. Querying
`?status=Pending` returns current queued/running work, and
`?status=Approved` returns publication records with explicit publication
freshness and human-approval metadata. Failed jobs remain visible without a
draft. Authorized editors can start a manual draft from a current publication
in an enabled target language. Saving and individually approving a draft that
replaces a publication require the displayed source version and update time.
The published text remains active until a reviewer explicitly approves the draft.
Stable reason codes appear on review responses. Retry remains limited by
the job's existing attempt policy and respects provider delay. A lost connection
after acceptance by the provider can lead to another paid request on retry.
