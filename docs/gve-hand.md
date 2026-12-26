# Gve Hand

A hand in a document.

- `eid` (`string`): the entity ID of the hand.
- `ownerId` (🧱 [`AssertedCompositeId`](https://github.com/vedph/cadmus-core/blob/master/docs/models/general/asserted-composite-id.md)): the link to the hand's owner, when identified and different from the default one. In the GVE project, the default owner is Goethe.
- `tag` (`string`): a generic tag used to group hands (e.g. main, secondary, etc.).
- `tool` (`string`): the tool used by the hand (e.g. pen, pencil, etc.).
- `color` (`string`): the color used by the hand (e.g. black, red, etc.).
- `notes` (`Dictionary<string, string>`): free text notes about any feature of the hand (e.g. initials, corrections, abbreviations, single signs, etc.), keyed by an arbitrary string.
