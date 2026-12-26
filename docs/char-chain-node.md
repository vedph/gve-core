# Char Chain Node

A character in the base text of a [snapshot](snapshot.md).

- `id`\* (`int`): the number assigned to this node in the context of its chain. It identifies the character in all the versions of the text.
- `index`\* (`int`): the index of the node in the base text.
- `label`\* (`string`): the human-friendly label of the node.
- `data`\* (`char`): the character. This is a UTF-16 code unit, so characters outside the Basic Multilingual Plane require two nodes.
- `sourceTag` (`string`): the tag of the version which first added this node to the chain.
- `features` (🧱 [`IDictionary<string, IList<Feature>>`](feature.md)): the features of this node, keyed by version tag. This is `null` when the node has no features in any version.
