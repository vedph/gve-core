# History

## 8.0.0

- 2027-01-01: 🐛 `CadmusGveApi`: updated the preview scripts (`wwwroot/preview-profile.json`) from the Cadmus API. The apparatus preview showed only the lemma, and the comment preview did not show links.
- 2027-01-01: TEI export: added options to the version renderer (`GveTeiTextTreeRenderer`) for explicit links between the elements of the same change. They are off by default, and the output does not change without them:
  - `JoinChanges`: a `substJoin` for each change represented by more elements (moves, swaps, split changes).
  - `ListTranspositions`: a `listTranspose` with a `transpose` for each swap.
  - `ChangeIdPrefix`: the prefix of the IDs added to the linked elements.
- 2027-01-01: ⚠️ TEI export: the export no longer depends on trace features. The chain still has them, as a description of each step:
  - the history of a version is rebuilt from the data of steps and the texts of their versions. The marks for deleted and added text (`$del`, `$seg-out`, `$seg2-out`) are set by the tree builder. The generated TEI does not change.
  - 🐛 snapshots whose operations were executed with `NoTraceFeatures` were exported without their changes, and with no error. Now they are exported like any other.
  - trace features of the chain are no longer copied into the export tree; so, `FeatureNames` only selects the other features.
  - removed option `TraceFeatureFlattening` from the tree builder: remove it from your configurations, or you will get an error.
- 2027-01-01: TEI export: added option `HistoryStart` to the tree builder, to show in each version either all the changes made since the base text (`BaseText`, default), or only those made since the nearest alteration stage it derives from (`PreviousStage`). Feature mappings for versions can also use `previous-version` and `previous-stage`.
- 2027-01-01: ⚠️ TEI export: alteration stages and lines:
  - 🐛 a version is an alteration stage only when its own operation has the `version` feature, whether it is global or short-lived or not. Before this, without `^` all the next versions were exported as stages too. This also applies to the stage names in the demo (`GveTextTreeBuilder.GetStageName`).
  - 🐛 stages without text are exported.
  - exporting a snapshot where an operation changes its input version in place throws an error, because the history of that version is lost.
  - 🐛 when lines are elements (`LineElement`), they are those of the version: a deleted line end no longer starts a new line, and is rendered with `lb` in its `del`; and blank lines are kept. This is done by the renderer: the block linear filter is not required, and cannot be used.
- 2027-01-01: TEI export: features can be selected and mapped to TEI in the configuration of each flavor:
  - added `GveFeatureMapping` and the `FeatureMappings` section. Each mapping selects features by name, value, or source type, and renders them as an attribute or as an element got from an XML template, in the list of operations, in the elements for changes, in versions, or in the annotated text.
  - the ready-made flavors include all the features of operations as generic pairs, except for those for visualization (`r_*`).
  - added options `IncludeOperationCode` (flavor) and `TextElement` (version renderer).
- 2027-01-01: 🐛 ⚠️ the first source of each operation was not added to the features of its output nodes, so that an operation with a single source added none. Now all of them are added, and replace those of the previous operations.
- 2027-01-01: ⚠️ TEI flavors: the TEI export is now defined by a JSON configuration, with any number of flavors:
  - added `GveRenderingFactory`, which builds a pipeline for each flavor in the configuration, and `GveRenderingPipeline`, which goes from a snapshot to the final document, including text filters. Wrong keys, IDs and options are errors.
  - added ready-made flavors `default`, `default-lines`, and `blocks`.
  - `GveSabaTextTreeRenderer` was replaced by `GveTeiTextTreeRenderer`, which only renders the content of a version, with configurable names for its elements and attributes, and either line elements or line breaks.
  - `GveSabaCompositeTextTreeRenderer` was replaced by `GveTeiAppTextTreeRenderer` (versions in an `app`) and `GveTeiBlockTextTreeRenderer` (versions in separate blocks). Derive from `GveTeiCompositeTextTreeRenderer` to add other structures.
  - added document templates.
  - `OperationIdPrefix` was moved from the renderer's options to `GveRendererContext`.
  - `GveTextTreeBuilder` can be configured with `GveTextTreeBuilderOptions`.
  - demo: the flavor can be chosen in the export tab, and a message tells when there are no staged versions to export.
- 2027-01-01: ⚠️ TEI export: the output of `GveSabaTextTreeRenderer` and `GveSabaCompositeTextTreeRenderer` is now standard TEI, valid against the `tei_all` schema:
  - added text is rendered with `add` rather than `ins`, which does not exist in TEI.
  - `source` is a pointer to the operation (e.g. `#op-70793a80b7`) rather than its text. The prefix can be changed with the new option `OperationIdPrefix`.
  - added `GveOperationListRenderer` to render the operations in a `listChange` element, for the header of the TEI document.
  - `lem` always comes before `rdg`, whatever the order of versions.
  - 🐛 `PreferredTag` can also be a version tag (e.g. `v4`); when it is not set there is no `lem`. Before this, a version tag was ignored, and without this option all the versions were rendered with `lem`.
  - the demo exports a minimal TEI document including the list of operations.
- 2027-01-01: 🐛 ⚠️ TEI export (`GveTextTreeBuilder`, `GveSabaTextTreeRenderer`): the history of each version is now got by replaying the operations which led to it, rather than by going backwards to guess where deleted text was. The output might change:
  - when versions branch, each one only has the changes of its ancestors. Before this, it could also have deletions and additions from other branches, be missing, or throw an error.
  - deleted text is always next to the text which replaced it, and has a trace feature also for the operation which had added it. Some deleted segments are now in a different position.
  - when text is moved or swapped, its previous changes stay at its original place.
  - the renderer pairs deletions and additions by their operation rather than by their position. When changes partially overlap, the most recent one is split into more elements with the same `source`.
  - with `LineElement`, a swap or replacement across lines has no more an empty `ins`.
  - annotations are no more rendered as additions.
- 2027-01-01: added tests for the history and rendition of versions, including random operations.
- 2027-01-01: faster character chains, with the same results: links are indexed by version tag, so that each operation reads only those of its versions rather than those of all the versions; following a path and copying a version scan these links once rather than once per node or link; and features are cleaned in a single pass.
- 2027-01-01: 🐛 annotating a range of nodes no more in a version changed in place (e.g. `(v1:v1) 2x2=Y` and then `2x2:`), or a node which never existed, looped forever: looking for the ancestor version having these nodes now always goes back in the steps history.
- 2027-01-01: 🐛 annotating text no more in the version (e.g. `2x2=XY` and then `2x2:`) copied the links of its ancestors into the new version, so that later operations on adjacent nodes could give wrong texts (e.g. `1+]Q` on `aXYde` gave `abcde` rather than `aQXYde`) or loop forever. Ancestors are now only read to find the annotated nodes, which get their features as before; so, these nodes are no more connected by links in the new version. Also, an annotation which fails because its nodes are not found no longer changes the chain.
- 2027-01-01: 🐛 deleting a range in place (e.g. `(v0:v0) 2x2-`) threw an error after having changed the chain; and deleting a single node in place by its index (e.g. `(v0:v0) @2-`) either added the operation's features to the node following it, or threw when it was the last one.
- 2027-01-01: 🐛 ⚠️ an operation which cannot be executed now always throws an `InvalidOperationException` and changes nothing (neither chain, features, nor steps). Before this, the following operations were silently accepted, and their output version was missing or wrong, so that the text was lost for all the next operations:
  - operations (except annotations) on a node no more in the input version, e.g. `2-` and then `2=X`.
  - moving a text inside itself (e.g. `2x3>]3`), and swapping a text with itself or with an overlapping one (e.g. `1x3<>2x3`).
  - using an input version which does not exist, or an output version which already exists but is empty.
- 2027-01-01: 🐛 other fixes in operations:
  - deleting the only node left in a version threw an error after having changed the features; it now gives an empty version, as when deleting a range.
  - after a version became empty, its tag could be assigned to another version.
  - additions and replacements in a version changed in place more than once added their features also to the nodes added there by the previous operations.
  - swapping in place by index (e.g. `(v0:v0) @0x2<>@3`) added features to the wrong nodes.
  - the left and right anchor trace features of a deletion were lost when their node already had other features.
  - when a version tag was the prefix of another one followed by `_` (e.g. `a` and `a_b`), their features were mixed, and `GetTagNodeFeatures` threw an error (also fixed in `GveTextTreeBuilder`).
  - a version tag ending with a very big number (e.g. `x99999999999`) made all the next operations fail.
- 2027-01-01: 🐛 `Chain<T>` fixes: `DeleteRange`, `SwapRanges`, `MoveRangeBefore` and `MoveRangeAfter` return false for invalid or overlapping ranges rather than corrupting the version; appending to an empty version works; an empty range can be inserted, and `Reset` accepts no nodes; the IDs of nodes added with their own ID are not assigned to other nodes.
- 2027-01-01: added tests comparing random sequences of valid and invalid operations with an independent model.
- 2027-01-01: demo app:
  - **layout**: the snapshot page now fills the window, with input at the left (can be hidden) and results in tabs at the right, each scrolling on its own; they are stacked on narrow screens. The list of characters has a maximum height. The sidebar and footer were replaced by a compact header.
  - **versions bar**: the version selected there is used by all the tabs, by the list of characters and by the diagram. Each version has its color, its staged name if any, and the operation generating it.
  - **diagram**: rewritten as SVG with a layout designed for chains: the base text flows in rows, and added nodes are stacked above the place where they are inserted. Links between the same nodes are drawn once with the tags of their versions, and nodes always connected in the same way are merged into a single box (optional). Selecting a version colorizes its nodes and links, and marks those it added or removed. Zoom (wheel, pinch, buttons, keys), pan and drag happen in the browser; a button shows the changes of the selected version, and clicking a node shows its versions, links, operations and features.
  - **diff** in texts and steps: added text is green, removed text is red and struck through. The comparison (with the previous version, the operation's input, or the base text) is based on nodes rather than characters, so that moved nodes are marked too. Annotated text is underlined.
  - **more data**: new features tab (with filter) and structure tab (versions statistics and nodes list, replacing the pie chart); operations also show their target, features and sources.
  - run also parses operations, and it does not block the UI; picking a preset runs it. A message tells when the results no more reflect the input.
  - removed the `Z.Blazor.Diagrams` dependency: it has no layout of its own and renders each node and link as a component via server roundtrips.
  - 🐛 fixes:
    - run used the operations parsed last, ignoring later changes in their text; clearing the text did not clear the operations.
    - after an error, results could mix data from different runs, and the last export was still shown after running again.
    - characters deleted by a replacement were not listed among the deleted ones, and the list was not updated when changing the base text.
    - once exported, exporting again did not open the export tab.
    - the version selected in features was lost at each refresh, and tags including `_` threw an error.
    - the steps of operations changing a version in place are now compared using the text at that step.
    - preset `digits` failed, because its swap relied on the old behavior where the target inherited the index mode of the source (`@8x8<>17x10`, now `@8x8<>@17x10`).
- 2026-12-29: updated packages.
- 2026-12-23: updated packages.

## 7.1.0

- 2026-12-21: 🐛 fixes to character chains, found by comparing the results of random operations with an independent simulation (each covered by regression tests):
  - adding more characters after the last one added the links between them twice, so that later operations on these characters gave wrong texts (e.g. losing characters), or looped forever (swaps). `InsertAfter` and `InsertRangeAfter` added nodes and links before delegating to `Append`/`AppendRange`, which added them again.
  - deleting (or replacing) a range of nodes at the end of the text left the old tail link in the new version, so that anything later added after its end was lost, and moving a node after its last one deleted the node.
  - moving a node after the node preceding it (i.e. already in place) deleted it; it now leaves the text unchanged, like moving ranges already in place (also for `MoveBefore`, whose adjacency check was ineffective).
  - replacing more characters with an empty value threw an index out of range error: it now deletes them.
  - an operation with an explicit output tag equal to an existing version (other than its input) merged the two versions into a corrupt one, which could make the request loop forever: it now throws an error (`GetExecutionTags`).
  - moving nodes added them again to the chain's nodes list.
  - a base text with characters outside the Basic Multilingual Plane (e.g. 𝔄) was refused by the API, as each UTF-16 code unit is a node, and JSON cannot read lone surrogates by default: `CharChainNode` now reads and writes them via `Utf16CharJsonConverter` and `Utf16StringJsonConverter`.
  - fixed the setup of two annotation tests, which wrote into an existing version.
- 2026-12-20: updated packages.
- 2026-12-17: operations DSL now covers all operation data, with full roundtrip:
  - added operation **sources** to the DSL, as space-delimited items appended at the end, with format `$ID:TYPE:RANK:NOTE` (only `ID` required; empty fields are left empty and trailing ones omitted; values with whitespace, `:`, `"` or `\` are quoted, with `\` escapes). E.g. `14×1="O" [immediate=1] $goethe_1:hand::"A note here" $riemer`. Reader/writer in new `OperationSourceDsl`.
  - fix: `ToString` now writes the `(ITAG:OTAG)` tags, and `^RANK` also when there are no group or features (both were lost in roundtrip).
  - more robust parsing: text which cannot be assigned to any DSL component (e.g. `1x1- junk`, an unterminated quoted value, invalid features, overflowing numbers) is now reported as an error rather than silently ignored; flag features like `[!a !b]` are now correctly split.
  - parsing errors are thrown as `OperationParseException` (derived from `FormatException`), carrying the error's position, length and reason; messages include the 1-based column.
  - added `CharChainOperation.ParseLines` to parse multi-line text, reporting the error's line number. The API `operations/parse` endpoint and the demo use it, so their error messages now include line and column.
- 2026-12-15: updated packages adding security pipeline.

## 7.0.2

- 2026-12-01:
  - updated packages.
  - fix to Mermaid diagram rendering in demo.
- 2026-11-24: updated packages.

## 7.0.1

- 2026-11-23: updated packages (support to history in editor).

## 7.0.0

- 2026-11-14: ⚠️ upgraded to .NET 11.

## 6.0.14

- 2026-11-10: updated packages.

## 6.0.13

- 2026-10-27:
  - updated packages.
  - refactored Dockerfile for Cadmus API to use multi-stage build with platform-specific base image for ASP.NET runtime and SDK.
- 2026-09-29: updated packages.
- 2026-09-22:
  - updated packages.
  - migrated to MTP test platform (<https://learn.microsoft.com/en-us/dotnet/core/testing/migrating-vstest-microsoft-testing-platform>).
  - removed obsoleted `TreeBuilder`.
- 2026-09-15: updated packages.
- 2026-09-14: updated packages.
- 2026-09-04: updated packages.
- 2026-08-21: updated packages.
- 2026-08-16: updated packages.
- 2026-08-13: updated packages.

## 6.0.12

- 2026-08-06:
  - fixed `CharChainAnnotateOperation` throwing when annotating text that a later operation has since replaced or deleted. Conceptually, an annotation may need to target text which is no longer part of the current version but is still relevant for visualization: e.g. a manuscript where "red" was first replaced by "blue", and then the author changed their mind and underlined the original "red" to mean its restoration — the underline must attach to the *old* "red" nodes (still present in the chain, just not in the current version's visible sequence), not to a hypothetical new "red" the author never actually wrote. Previously, resolving the annotation's target range failed with "Node not found"/"End node not found" as soon as the referenced nodes were no longer reachable by following the links of the operation's input version. Now, when that lookup fails, the operation backtracks through ancestor versions (the input of the input, and so on, up to the base version, using the input/output tag chain recorded in `ChainOperationContext.Steps`) until it finds a version where the target nodes are still reachable, then merges that ancestor's link structure into the output version (via the existing `Chain.AddVersion`, which only adds a link when no link with the same tag/source/target already exists) so the nodes become resolvable there too, without altering the text produced by that version. If no ancestor contains the nodes, the original exception is still raised. This is intentionally limited to the annotate operation, since it is the only one that does not alter the text, so retargeting/backtracking cannot corrupt other versions. Added tests for single- and multi-level backtracking and for the case where the nodes never existed (which must still throw).
  - updated packages.

## 6.0.11

- 2026-08-03: updated packages.
- 2026-08-02:
  - added hint.
  - updated packages.
  - fixed `CharChainSwapOperation`: its "TO" coordinate (To/ToRun/ToAsIndex) was resolved through the shared `GetReferenceNodes` helper, but that helper always used the operation's `AtAsIndex` property — meant for `At` — regardless of what locator was actually being resolved. So whenever `ToAsIndex` differed from `AtAsIndex` (e.g. targeting one side by ID and the other by index), the TO node was resolved with the wrong ID/index mode — sometimes hitting the wrong node, sometimes throwing "Node not found".
  - fixed `@` parsing with TO coordinates.
- 2026-07-24: added hint.
- 2026-07-23: updated packages.

## 6.0.10

- 2026-07-22: updated packages.
- 2026-07-20:
  - updated packages.
  - more hints.

## 6.0.9

- 2026-07-10:
  - updated hints and animations in seed profile.
  - updated to core Cadmus packages version 14.
- 2026-07-03:
  - fixes to animations (to fix dotted line rendering).
  - more hints. 
- 2026-06-30: minor improvements to demo UI (image 6.0.9).
- 2026-06-28: refactored demo sample for trace features.
- 2026-06-27: improved demo UI layout.

## 6.0.7

- 2026-06-22:
  - updated packages.
  - raised `ParsableTextBindingModel`'s text max length from 5000 to 20000.

## 6.0.6

- 2026-06-12: fixes to `Chain`'s `MoveRangeBefore` and `MoveRangeAfter`.

## 6.0.5

- 2026-06-12:
  - added hints `scribble-wavy`, `checkmark`, `circle-dotted`, `nota-bene`.
  - updated packages.
- 2026-06-06: added hints `slash-double` and `backslash-double`.
- 2026-05-28: updated hints.

## 6.0.4

- 2026-05-28:
  - updated packages.
  - added escapes for operation DSL syntax in operation value and feature values. You can now escape `"` with `\"` and `\` with `\\` in operation DSL syntax. This allows you to use these characters in operation values and feature values without breaking the DSL syntax.
  - ensure that an empty feature value is rendered as `""` in DSL.

## 6.0.3

- 2026-06-26: refactored some hints.
- 2026-05-21:
  - updated packages.
  - added hints.
  - renamed hints: `snake-e` and `snake-w` to `snake-left` and `snake-right`; `note` to `note-above`; reordered all hints.

## 6.0.2

- 2026-05-14:
  - removed solid features and added source-of features in thesauri `snapshot-feat-names` and `snapshot-feat-values`; removed solid property from hints in profile settings.
  - added new hints: `line-bottom-dotted`, `line-top-dotted`.
  - updated packages.
- 2026-05-13: reordered feature names in thesaurus.

## 6.0.1

- 2026-05-06:
  - added snake-e to settings and `snapshot-feat-values` thesaurus.
  - updated packages.
- 2026-04-26: more entries added to `text-passage-tags` thesaurus.

## 6.0.0

- 2026-04-26: added references to NDP parts for `TextPassagesPart` and its seeder.
- 2026-04-25:
  - ⚠️ [refactored core and API for features](REFACTOR.md).
  - added to profile settings new hints: line-bottom, line-top, line-left, line-right, hamburger, hotdog.
- 2026-04-24:
  - thesauri.
  - updated packages.
- 2026-04-17:
  - updated packages.
  - added scripts to features and more hands in thesauri.

## 5.0.5

- 2026-04-16:
  - updated packages.
  - updated settings for hints to be equal to those in gve-snapshot-rendition `h5-48.settings.json`.
  - added thesauri `snapshot-source-ids`, `snapshot-source-types` and updated `snapshot-feat-names` and `snapshot-feat-values` refactoring colors and adding sheet number for foliation.
  - fixed unified versioning.
- 2026-04-15: added red pencil.
- 2026-04-13: updated packages.
- 2026-04-08: `categories:content` thesaurus entries.
- 2026-04-07: updated packages.
- 2026-03-04: added `proposal` to feature names thesaurus (`snapshot-feat-values`).

## 5.0.4

- 2026-03-25:
  - updated packages.
  - 🆕 added `models` to `settings` for facet editor.

## 5.0.3

- 2026-03-19: updated packages.
- 2026-03-18: updated packages.
- 2026-03-03: updated packages.
- 2026-02-25:
  - updated packages.
  - updated thesaurus `snapshot-feat-values`.

## 5.0.2

- 2026-02-19:
  - 🆕 added get operations DSL endpoint to GVE API.
  - added preset to demo app.
  - updated packages.
- 2026-02-17: updated packages.

## 5.0.1

- 2026-02-16: updated packages (integrating new Cadmus API import controllers).
- 2026-02-13:
  - changed/added thesauri `categories_support`, `physical-state-features`, `cod-shelfmark-libraries`.
  - added settings `it.vedph.codicology.shelfmarks`.
  - changed facets: moved physical states part from carrier facet into snapshot facet.
- 2026-02-05: removed shelfmarks part from snapshot item.
- 2026-02-02: updated packages.

## 5.0.0

- 2026-01-29: fixes to Docker files.
- 2026-01-25: updated profile settings.
- 2026-01-24: updated profile settings.
- 2026-01-22:
  - ⚠️ refactored models to remove visuals from operations.
  - refactored solution by centralizing package management and versions.
  - updated packages.
- 2026-01-19:
  - updated packages.
  - replaced external IDs with links in Cadmus editor profile.

## 4.0.4

- 2026-01-08:
  - updated packages.
  - added `log` to feature names thesaurus.
- 2026-01-06: updated thesauri and hints.
- 2026-01-05: added more hints to Cadmus API profile for GVE.
- 2026-01-02:
  - added settings to Cadmus API profile for GVE hints.
  - updated packages.
- 2025-12-14:
  - refactored rendition features thesauri.
  - updated packages.

## 4.0.2

- 2025-12-10:
  - updated packages.
  - completed preset for demo.
  - Docker image for demo.
- 2025-12-07:
  - in text controller supply `sourceTag` for `TaggedNodes` in result when it is empty because it corresponds to the base text. In this case supply `v0`.
  - in demo updated presets.
- 2025-12-05:
  - fixed preset.
  - updated packages.
- 2025-12-02: multiline text in demo grid.
- 2025-12-01:
  - added "build request" command to demo.
  - fixed ordering of tags in `Chain`.`GetDistinctTags`.
- 2025-12-01:
  - updated packages. Docker image for demo.
- 2025-11-28: adjusted thesauri entries.
- 2025-11-26: thesauri entries.

## 4.0.0

- 2025-11-26: Docker image.
- 2025-11-24: ⚠️ upgraded to NET 10.
- 2025-11-20:
  - thesauri entries.
  - removed sparse lines as items from profile and added sparse flag.
- 2025-11-18: thesauri entries.
- 2025-11-11: thesauri entries.
- 2025-11-06: more thesauri entries.
- 2025-11-05: updated packages.

## 3.0.6

- 2025-10-31: updated packages.
- 2025-10-30:
  - updated packages.
  - refactored profile removing epigram version.
  - changed some thesauri entries.
  - replaced dead service `via.placeholder.com/800x600` with https://placehold.co/800x600.
- 2025-10-24: added features to thesauri.

## 3.0.5

- 2025-10-24: updated packages and generated Docker image for Cadmus API.
- 2025-10-22: updated API model for returned result in run operations so that now the full operation metadata are returned, and not just a subset of them. Also all the operations receive a `dsl` property with their text representation.
- 2025-10-20: moved `Type` to `OperationMetadata` so that it is returned with run operations result by API.
- 2025-10-18:
  - added left/right anchor trace features for delete operations.
  - fixes to trace features for the output version.
  - increased all patch version numbers.
- 2025-10-15: updated packages and facets.
- 2025-10-08: updated packages.
- 2025-10-01: added import configurations to CLI tool.
- 2025-09-23: refactored profile.

## 3.0.4

- 2025-09-22: updated packages.
- 2025-09-19: added sparse lines (with facet equal to epigram version) to profile.
- 2025-09-17: updated packages.

## 3.0.3

- 2025-09-04: added doc references to all facets.
- 2025-09-03:
  - updated packages.
  - added `GveHandsPart`.
  - generated and published image for Cadmus GVE API 3.0.2.
- 2025-08-31: fixes to profile.
- 2025-08-30:
  - updated packages.
  - refactored Cadmus API profiles.
- 2025-08-02: updated packages.
- 2025-07-12: updated packages.
- 2025-07-02:
  - updated packages.
  - added export controller to Cadmus API.

## 3.0.1

- 2025-05-27: Docker image.
- 2025-05-21:
  - updated packages.
  - refactored Docfx.
- 2025-05-17:
  - updated packages.
  - fixed some tests after export refactoring.
  - refactored Dockerfile and built Docker image for demo 3.0.0.
- 2025-05-08: updated packages.
- 2025-05-03:
  - updated packages.
  - updated Cadmus GVE preview config for migration V3.
  - removed `Proteus.Rendering` from this solution and added a dependency to this same project once refactored for Cadmus migration V3.
- 2025-04-26: updated packages.

## 3.0.0

- 2025-04-04:
  - ⚠️ refactored to use `StringPair` from `Fusi.Tools` as the base for features removing `NamedValue` which had the same model. This is a breaking change even if the model is the same.
  - temporarily added to this solution a Proteus library project (`Proteus.Rendering`) which has NO dependencies on GVE. It is GVE which, together with Cadmus migration subsystem, will depend on it once this is completed. For this reason most of its code derives from `Cadmus.Migration` with minimal adjustments to make it more generic and independent from both Cadmus and GVE.
- 2025-04-03: fixed bug in chain's delete range.
- 2025-04-01: updated packages.
- 2025-03-29: updated packages.
- 2025-03-20:
  - added no trace features option to demo.
  - updated packages.
- 2025-03-15: updated packages.
- 2025-03-05: updated packages (Fusi.Tools 7 incorporating tree version merging).
- 2025-03-04: updated packages (Cadmus migration V2).

## 2.0.4

- 2025-02-20:
  - updated packages.
  - fixed thesauri import in Cadmus API.
- 2025-02-05: updated packages.
- 2025-01-28: updated packages.
- 2025-01-20: updated packages.

## 2.0.3

- 2025-01-15:
  - fix to `ChainOperationContextFeats.GetNodeFeatures` (need to look only at a single tag).
  - updated packages.

## 2.0.2

- 2025-01-12: updated packages.
- 2025-01-10: updated packages.
- 2025-01-07: updated packages.
- 2024-12-22: updated packages.
- 2024-12-11: added endpoint `api/text/operations/run/chain`.
- 2024-12-10: upgraded Gve.Demo to .NET 9 restoring the dependency from project in the same solution.
- 2024-12-03: updated packages.

## 2.0.1

- 2024-11-28: added `isNewTextHidden` to operation diplomatics.
- 2024-11-24: moved controllers to libraries to allow sharing among APIs.
- 2024-11-23: updated packages.

## 2.0.0

- 2024-11-19: ⚠️ upgraded to .NET 9 except for `Gve.Demo` which is being held back by its dependencies. To allow for the upgrade, the `Gve.Demo` project dependency on `Gve.Text` has been moved to a NuGet package rather than to the project in this solution. As soon as the required packages are updated, the project dependency will be restored.

## 1.0.5

- 2024-11-12:
  - added `opid` feature to each node added by an operation (insertion or replacement). This allows to immediately identify the source of each node when it does not belong to the base text. Base text nodes are those whose IDs range from 1 to N where N is the length of the base text.
  - extended behavior of `x` in `ChainOperationContextFeats.UpdateFeatures` to `y` too, under the assumption that an operation adds characters on the same line, where one is after the other. Should you find a corner-case situation where this is not true, you can multiply the operations, each with its own `x` and `y` features.

## 1.0.4

- 2024-11-11: fix to `ChainOperationContextFeats.UpdateFeatures` for `x` feature: when the feature name is `x`, it is set only for the first node in the set of the operation's target nodes. This allows for correct positioning of newly added nodes (via insertion or replacement). When adding a new set of nodes, the first node is the one that actually gets positioned by `x`, while the others are positioned next to it. Otherwise, all the new nodes would get the same `x` coordinate, and thus be displayed one on top of the other.

## 1.0.3

- 2024-11-05:
  - fix to swap operation.
  - updated packages.
- 2024-10-26: refactored Blazor demo removing Bootstrap.
- 2024-10-22: updated packages.
- 2024-10-18: updated packages.
- 2024-10-08: updated packages.
- 2024-09-25: updated packages.
- 2024-09-13:
  - updated packages.
  - added `--platform=$BUILDPLATFORM` to Docker build.
- 2024-07-08:
  - added tags endpoint.
  - adjusted annotation operation so that it generates a new version cloning it from the input one and then adding its annotations.
  - added DTOs for snapshot timelines.
- 2024-07-07: updated packages.
- 2024-06-26:
  - updated packages.
  - added Cadmus parts.
- 2024-06-20: fix to non copied tagged node features in context when running an operation.
- 2024-06-17: fix to text controller node feature key.
- 2024-06-09: updated packages.
- 2024-05-31:
  - updated packages.
  - refactored binding model for run operation to accept an array of character objects rather than a string.
- 2024-05-25:
  - minor renamings.
  - updated packages.
- 2024-05-16: added `refNodeIds` to `ChainOperationContextStep`. This provides the reference nodes of each executed operation, which are useful to locate their visuals with reference to the base text.
- 2024-05-05: added nodes to API results.
- 2024-05-03: more controls in demo.

## 1.0.1

- 2024-05-03:
  - fixes to operations.
  - added chars view to demo.
- 2024-04-15: updated packages.
- 2024-03-25: started refactoring infrastructure for chain, removing legacy operation families.
- 2024-03-23: replaced demo.
- 2024-02-27: new Docker image.
- 2024-02-24: refactored tree node and moved into `Fusi.Tools` version 5.0.0.
- 2024-02-20: changed `VarOperation` ID to string and used [Nanoid](https://github.com/ai/nanoid) to generate IDs equal both on client and server side.
- 2024-02-06: updated packages.
- 2024-01-30: added Docker for demo.
- 2024-01-15: added Cadmus-related packages.
- 2024-01-09:
  - updated packages.
  - make `Feature`'s `Value` optional.
  - more tests.
  - refactored diplomatic models.
- 2023-12-14: updated packages.
