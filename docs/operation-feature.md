# Operation Feature

A [feature](feature.md) attached to an [operation](char-chain-operation-source.md). It extends `Feature` with some properties which drive its application to the operation's output.

- `name`\* (`string`), `value` (`string`), `setPolicy` (`FeatureSetPolicy`): see [`Feature`](feature.md).
- `isNegated` (`boolean`): true if any existing feature with the same name should be removed.
- `isGlobal` (`boolean`): true if the feature refers to the output text as a whole, rather than to the characters affected by the operation.
- `isShortLived` (`boolean`): true if the feature is removed on the next update.
