# Char Chain Operation Source

An editing operation of a [snapshot](snapshot.md). Each operation takes a version of the text as its input, and produces another version as its output.

- `id`\* (`string`): the operation's identifier.
- `type`\* (`OperationType`): the operation's type. This is a number: 0=`Replace`, 1=`Delete`, 2=`AddBefore`, 3=`AddAfter`, 4=`MoveBefore`, 5=`MoveAfter`, 6=`Swap`, 7=`Annotate`.
- `rank` (`short`): the certainty rank: 0=not specified, 1=most probable, 2=less probable, etc.
- `groupId` (`string`): the optional group identifier. All the operations in the same group are considered as a unique virtual operation.
- `inputTag` (`string`): the tag of the input version. If not specified, it is the output of the previous operation.
- `outputTag` (`string`): the tag of the output version. If not specified, it is automatically generated.
- `at`\* (`int`): the first character the operation refers to. This is the ID of its [node](char-chain-node.md), unless `atAsIndex` is true.
- `atAsIndex` (`boolean`): true if `at` is an index rather than a node ID.
- `run`\* (`int`): the count of characters the operation refers to, starting from `at`.
- `to` (`int`): the target character (for move and swap only). This is a node ID, unless `toAsIndex` is true.
- `toAsIndex` (`boolean`): true if `to` is an index rather than a node ID.
- `toRun` (`int`): the count of characters starting from `to` (for swap only).
- `value` (`string`): the primary argument of the operation: the new text for replacements and additions.
- `features` (🧱 [`IList<OperationFeature>`](operation-feature.md)): the features to be attached to the result of this operation.
- `sources` (🧱 [`IList<OperationSource>`](operation-source.md)): the sources of this operation.
