# Menu item size translations

Deploy the additive `20261126195508_AddMenuItemSizeTranslations` migration before starting the updated API and translation workers. It creates `MenuItemSizeLabels` and `MenuItemSizeTranslations`. Existing menu items, size JSON, and orders are preserved.

The menu item and its existing size ID uniquely identify a source label. The label's separate internal ID is used by the translation queue and the owner workspace. Updating a label advances its source version. Prices, discounts, availability, sorting, and changes to the parent item's wording do not advance that version. A label keeps its recorded authored language if the restaurant changes its primary language. The next explicit label edit uses the new primary language. Workers read current parent context when working on a label and preserve manually published text.

Publishing a localized label changes only the name in the public menu response. Price calculation, selection and checkout use persistent size IDs, and order snapshots retain the source size wording recorded by the ordering service.

## Initialize existing sizes

Use an authenticated restaurant account with `TranslationsRetry` permission to submit this request for a menu item that already has sizes.

```http
POST /api/v1/admin/restaurants/{restaurantId}/translations/sizes/{menuItemId}/initialize?batchSize=20
```

When the response contains a `nextAfterSizeId`, send it as `afterSizeId` on the next call. The batch size is limited to 20. Each call initializes source records for the selected portion of a single item's sizes and reuses the existing idempotent queue for enabled translation targets. The restaurant's translation mode still controls whether jobs are queued. Restarting with the first batch is safe.

This operation handles existing sizes with the restaurant's configured languages. It performs no provider requests in the API and does not enable a language or scan the database at startup. The future language preparation and historical backfill workflow belongs to Phase 3C.
