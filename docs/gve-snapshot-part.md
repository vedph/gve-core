# Gve Snapshot Part

A snapshot, i.e. the recipe for the transformations of a base text into multiple versions. See the [snapshot model](https://vedph.github.io/gve-doc/model/snapshot.html) for its concepts.

🔑 `it.vedph.gve.snapshot`

- `value`\* (🧱 [`Snapshot`](snapshot.md)): the snapshot.

This part also provides the base text of its item for the functions which require a text, by concatenating the characters of all the text nodes, sorted by their index.

## Thesauri

- `value.operations.features.name`: 📚 `snapshot-feat-names`
- `value.operations.features.value`: 📚 `snapshot-feat-values`
- `value.operations.sources.id`: 📚 `snapshot-source-ids`
- `value.operations.sources.type`: 📚 `snapshot-source-types`

In `snapshot-feat-values`, each entry ID is the ID of a feature name from `snapshot-feat-names`, followed by a colon and the value's ID: e.g. `r_fore-color:red` is the value `red` for feature `r_fore-color`. Features without entries in this thesaurus have a free value.

## Settings

Optional editor settings, under key `it.vedph.gve.snapshot` (or `it.vedph.gve.snapshot_ROLE` for a part with role `ROLE`): these are the settings of the [snapshot rendition](https://github.com/vedph/gve-snapshot-rendition) component. Among them:

- `fontSize` (`number`), `fontFamily` (`string`), `foreColor` (`string`): the default font size, family, and color of the text.
- `hints`: the definitions of the hints used in the rendition, keyed by their ID. They also provide the previews for the values of feature `r_hints` in the editor.
- `animations`: the definitions of the animations used in the rendition, keyed by their ID.
- `debug` (`boolean`): true to emit debug information in the browser console.

Also, the settings under key `gveFeatureProperties` define the default properties of features, keyed by feature name. Each has these properties:

- `setPolicy` (`string`): `multiple`, `single`, or `single-first`.
- `isNegated` (`boolean`)
- `isGlobal` (`boolean`)
- `isShortLived` (`boolean`)

>The names of the features which can have multiple values separated by spaces are listed in `multiValuedFeatureIds` in the `env.js` file of the frontend app, also separated by spaces (default: `r_hints`).
