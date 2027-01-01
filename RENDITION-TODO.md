# TEI Rendition: Open Issues

Working notes for the revision of TEI rendition in GVE and Cadmus. They track what was decided and what is still to be discussed or done. Update this file whenever a decision is taken or a task is completed.

Background: the documentation in `gve-doc/export` and `cadmus-doc/migration/export/rendition`. Each has a `limits.md` page with details about the issues listed here. When an issue is fixed, update that page and the samples too.

Status: `[ ]` open, `[?]` under discussion, `[>]` decided, to be implemented, `[x]` done.

## Done

- [x] Align the documentation of both projects with the code (2027-01-01).

## 1. GVE: Pairing and Branching (done, 2027-01-01)

- [x] **G1 pairing**: a deleted segment was paired with whatever followed it, even when it came from another operation.
- [x] **G2 branching**: deletions were restored from all the versions created before, rather than from the ancestors only.
- [x] **G4 annotations**: they were rendered as insertions.
- [x] **G10 line ends**: with `LineElement`, a deleted segment ending a line left an empty `ins`.

Decisions:

- **D1**: each version is built by replaying forward the operations which led to it (`GveVersionReplayer`).
- **D2**: when moving or swapping text which was already changed, its previous changes stay at its original place.
- **D3**: when changes partially overlap, the most recent one is split into more elements with the same `source` (`GveChangeMapper`).

## 2. GVE: Standard TEI (done, 2027-01-01)

- [x] **G3 TEI validity**: `ins` was not a TEI element; `source` had the operation's text rather than a pointer; `lem` could follow `rdg`. Checked with 2,500 random exports against the `tei_all` schema (P5 4.12.0).
- [x] **G7 preferred version**: only `$first` and `$last` worked, and there could be more than one `lem`.

Decisions:

- **D4**: the output uses standard TEI only. Saba 1919 is just one of the possible flavors, and others will be got from different modules or configurations (see G13).
- **D5**: added text is `add`; `source` points to the operation.
- **D6**: operations are described in a `listChange`, to be placed in `teiHeader/profileDesc/creation` (`GveOperationListRenderer`).

## 3. GVE: Flavors (done, 2027-01-01)

- [x] **G13 flavors** and **G11 configuration**: each flavor is a full pipeline defined in JSON (`GveRenderingFactory`, `GveRenderingPipeline`). Presets: `default`, `default-lines`, `blocks` (`Gve.Migration/Assets/Flavors.json`). Checked with 3,000 random exports against `tei_all`. See `gve-doc/export/flavors.md`.
- [x] **G8 inner options**: each renderer has its own options in the configuration.
- [x] **G15 full document**: document templates with processing instructions.

Decisions:

- **D7**: details are options; structure is a module. A single version renderer (`GveTeiTextTreeRenderer`) is shared by all the layouts (`GveTeiAppTextTreeRenderer`, `GveTeiBlockTextTreeRenderer`).
- **D8**: a wrong configuration is always an error, unlike in Cadmus, where wrong references are ignored.
- **D9**: a custom configuration replaces the preset one; they are not merged.
- **D10**: components with `Saba` in their name were removed, without keeping compatibility.

## 4. GVE: Features (done, 2027-01-01)

- [x] **G16 richer operations**: each flavor has rules (`FeatureMappings`) to select features and render them as attributes or as elements, in operations, changes, versions, or text. They also include sources, rank, group, and versions of operations. See `gve-doc/export/features.md`. Checked with 2,400 random exports with features against `tei_all`.
- [x] **G19 annotations**: their features can be rendered on the annotated text (target `Text`).
- [x] **G20 first source lost** (`Gve.Text`): the first source of each operation was not added to the features of nodes.

Decisions:

- **D11**: GVE has no built-in knowledge of any feature. Selection and mapping are up to the configuration; by default, all the features of operations are generic pairs (`fs`), except for those for visualization (`r_*`).
- **D12**: elements are defined by XML templates, so that any encoding is possible.
- **D13**: the mapping for the Venetian Epigrams is an example in docs and tests (`Assets/GveFlavor.json`), not a preset.

## 5. GVE: Alteration Stages and Lines (done, 2027-01-01)

- [x] **G5 changes in place**: exporting a snapshot with a version changed in place is an error.
- [x] **G6 emptied versions**: exported when they are alteration stages.
- [x] **G22 stages**: a version is a stage only when its own operation has the `version` feature. Before this, a feature which was not short-lived also marked all the next versions.
- [x] **G10b deleted line ends**: lines are now handled by the renderer rather than by a filter, so that `l` elements are those of the version.
- [x] **G23 changes of each stage**: option `HistoryStart` of the tree builder: `BaseText` (default) or `PreviousStage`. The previous stage can be exported via feature mappings (`previous-version`, `previous-stage`).

Decisions:

- **D14**: each operation generates an alteration, i.e. a new output; only those marked with `version` are alteration stages, and these are the versions to be encoded in TEI. So, changes in place are not supported by the export, even if they are by the chain.
- **D15**: a deleted line end is `lb` inside `del`, in the same line.

## 6. GVE: Others

- [x] **G9 feature names**: they were not applied to features of previous versions when flattening. Now flattening is gone (see G24).
- [x] **G24 trace features**: the export does not depend on them any more (decided on 2027-01-01). They stay in the chain as an optional description of each step, used by the result view of the snapshot editor (`chain-result-view` in `gve-shell`) and available to API clients.
  - the replay uses the data of steps and the texts of their versions; `$del`, `$seg-out` and `$seg2-out` in the export tree are set by the builder.
  - operations executed with `NoTraceFeatures` are exported correctly.
- [ ] **G25 anchors of deletions**: in `Gve.Text`, a delete operation adds `$left-anchor` and `$right-anchor` even with `NoTraceFeatures`. No effect on the export.
- [x] **G14 relations**: options of the version renderer, off by default (decided on 2027-01-01): `JoinChanges` (`substJoin` for moves, swaps, split changes) and `ListTranspositions` (`listTranspose` for swaps). Moves have no `transpose`, because in TEI it requires at least two elements to be recombined.
- [ ] **G21 repeated text features**: they are repeated for each portion of a text having changes or many lines. Consider `spanGrp` or other stand-off forms (see G17).
- [ ] **G17 other structures**: an apparatus with an `app` for each point of variation; versions in separate documents (the pipeline has a single output); stand-off. To be designed on real needs.
- [ ] **G18 configuration in apps**: the demo uses the presets only, the API has no export. Consider letting them use custom configurations.
- [ ] **G12 performance**: review on long texts. With 2,000 characters and 60 operations, building the last version takes about 0.15 s.

## 7. Cadmus

- [x] **C1 stand-off** (decided on 2027-01-01, see [below](#design-cadmus-stand-off-c1)): layers are exported in separate files, linked to the text via a single table of links; layers without a renderer are ignored; output is valid TEI.
- [x] **C2 default setup**: filters merging text and splitting lines were silently skipped with the default provider, so lines were lost. Now the Proteus assemblies are always registered, and a component which cannot be found is an error (decided on 2027-01-01).
- [x] **C3 wrong lemma**: fragment `@1` was confused with `@10`.
- [x] **C4 apparatus** (decided on 2027-01-01): in the embedded apparatus, an entry spanning more lines is a single `app`, with `lb` in its `lem`. In parallel segmentation it is still repeated: see C5.
- [x] **C5 parallel segmentation** (decided on 2027-01-01, see [below](#design-cadmus-parallel-segmentation-c5)): an embedded apparatus where each `app` has all the witnesses, built from the linear tree.
- [x] **C6 line ends**: `xml:id` of `seg` was duplicated.
- [x] **C7 flags**: `Off` was ignored when an item had no flags.
- [x] **C8 group templates**: head and tail were never emitted. Now each group is wrapped in them, in the text flow.
- [x] **C9 plain text** (decided on 2027-01-01): added a plain text renderer; the text tail is written in each file; group IDs are valid and unique file names. Without grouping there is still a single file.
- [x] **C10 empty text and blank lines**: an empty text stopped the export; blank lines were lost, so that the next line numbers were wrong.
- [x] **C11 `ZeroVariantType`** was also added to `lem`.
- [x] **C24 layers selection** (decided on 2027-01-01, from C12): option `LayerKeys` of composers, by role ID or type and role ID.
- [x] **C25 export context** (decided on 2027-01-01): the `render` command of the CLI tool passes the repository and a logger to the composer, so that filters requiring the database have effect in exports, and warnings are shown.
- [x] **Test on real data** (2027-01-01): export of `cadmus-sidon` (109 items, 280 apparatus entries) in the 3 TEI outputs and plain text: all valid, and equal to the data.
- [x] **C26 sentence split filter**: after the first parenthesis it never left the "black" section, so that the next sentences, even in the next items, were not split. A stop right after the parenthesis was ignored, too. Found in the test on real data.
- [x] **C27 Sidonius sample**: `samples/tei-simple.md` shows the current output, generated from `cadmus-sidon`.
- [x] **C12 composites**: composite filters and renderers are configurable from JSON, with option `InnerKey` as in GVE.
- [x] **C31** (from C12) duplicated classes: the second one of each pair is now obsolete, and just uses the first one. `XmlTextTreeRendererOptions` (`Proteus.Rendering` and `Cadmus.Export.ML`); standard factory providers (`StandardRenderingFactoryProvider` in `Cadmus.Export`, `StandardCadmusRenderingFactoryProvider` in `Cadmus.Api.Services`). The two `MongoThesRendererFilterOptions` only share their name: they are for different filters, with different defaults.
- [ ] **C32** (from C12) apparatus helper, renderers and filters limited to token layers.
- [x] **C14 merging features without value**: `ExportedSegment.MergeSegments` (`Proteus.Rendering`) threw when a feature had a null value. GVE still uses empty values, which is harmless. Also, merging no more changes the source tree.
- [x] **C15 order of text filters**: they are now applied in the order of `FilterKeys` (before, in that of `TextFilters`).
- [x] **C16 apparatus additions** (decided on 2027-01-01): in the stand-off and embedded apparatus, the `rdg` of an addition is the full reading, with a space by default (`AdditionSeparator`).
- [x] **C17 embedded apparatus validity** (decided on 2027-01-01): same rules of the stand-off apparatus, always on: single `lem` coming first; `note` rather than `witDetail` for authors; no empty `rdg` for notes.
- [x] **C19 additions in parallel segmentation** (decided on 2027-01-01): as for C16, the text of a version with an addition is the full reading, with the same option.
- [x] **C21 base text lost** (decided on 2027-01-01): in the embedded apparatus, a fragment without any accepted entry now has a `lem` with the base text.
- [x] **C22 duplicated base reading** (decided on 2027-01-01): when no entry is accepted, the first one whose reading is exactly equal to the base text is the `lem`, with its witnesses, both in the embedded and in the stand-off apparatus.
- [ ] **C23 `app-parallel` filter**: version tags leak between branches, and entries spanning more segments are repeated. No effect on the builtin TEI output.
- [x] **C20 subrange**: an entry with a `Subrange` has its full reading in the three TEI outputs.
- [x] **C28 more subranges per witness** (decided on 2027-01-01): when a witness has variants for different words in entries of the same fragment, they are combined in a single reading. See the design at the end of this document.
- [x] **C30 tag and omission** (decided on 2027-01-01): the type for omissions (`ZeroVariantType`) is always the `type`, and the tag, if any, becomes the `subtype`. In TEI `type` is a single word.
- [ ] **C29** `GroupId` of apparatus entries is not rendered.
- [ ] **C18 single document**: option for text and layers in the same TEI document, if required.
- [x] **C13 preview scripts**: the apparatus and comment scripts of the API profile (Cadmus and `CadmusGveApi`) were out of date, so that variants, witnesses, and links were not shown. They are now tested with the true models. The docs explain how to update a script.
- [x] **C33 preview scripts in other projects**: the 22 profiles of projects on Cadmus 18.2 now have the scripts (and the section names, keys and filter IDs) of the Cadmus API; the changes are uncommitted in each repository, to be reviewed. Left as they are: Gisarc and Ingra, which use old Cadmus packages (Cadmus.Export 6.0.0 and 3.0.2) and must get the new profile when they are upgraded; the projects under `Old`.
- [x] **C34 `cadmus-previews` repository**: the apparatus, comment and note scripts are aligned with those of the Cadmus API (also in their CSS classes); the chronology script, which is found only there, now deals with null and zero properties and shows the text it refers to. The changes are uncommitted, to be reviewed.

## Suggested Order

1. release: the `tei-rendition` branches are merged, and the versions are set (Cadmus 19.0.0, GVE 8.0.0). Left: check the previews in the editor and the export of a project with comments, groups, or poetry; publish Cadmus; update `Proteus.Rendering` in GVE, test, and publish it; then update all the Cadmus projects except those under `Old` (Gisarc and Ingra also need the new preview profile)
2. G17, when a real example of another structure is available
3. the others

## Design: Cadmus Stand-off (C1)

Status: **implemented** on 2027-01-01. It also covers C3 (wrong lemma) and the duplicated `xml:id` of C6.

**Causes.** (a) The composer serializes each layer part as `IPart`, so its fragments are lost. (b) The text renderer and the layer renderers assign IDs separately, from different keys. (c) Fragments are matched by the start of their ID, so `@1` also matches `@10`. (d) The containers in use (`div` inside `standOff`, no `teiHeader`) are not valid TEI.

**Core idea: one table of links per item.** After the tree filters have run, a single component walks the tree, gives each annotated segment its own `xml:id`, and records for each fragment ID the ordered list of its segments. The text renderer and all the layer renderers read this table, and no one else assigns IDs. A fragment crossing lines or overlapping others just has more segments.

**Steps**

1. Link table, stored in the renderer context; exact match of fragment IDs; one ID per segment, also after line splitting.
2. Layers serialized by their own type. Before rendering, each fragment in the JSON code receives its pointers (e.g. `_target`), so that the generic XSLT renderer can handle any fragment type by configuration only, without code.
3. Apparatus renderer: a `listApp` with one `app` per fragment, using `from` and `to`; the header declares `variantEncoding` with `double-end-point` and `external`. Other layers: typically `note` or `span` with `target`, as defined by the XSLT of each layer.
4. Pointers include the file name when layers are in separate files (`base-text.xml#seg1`); the prefix is an option.
5. Valid default head and tail for each file, including a minimal `teiHeader`; sanitized file names.
6. Only layers having a renderer are collected, so that the text has no `seg` which nothing points to.

**Prototype** (outside the repositories): 25,624 random fragments, overlapping, crossing lines or covering part of a token, all got segments with exactly their text; the segments of a fragment were always contiguous, so `from`/`to` is safe. The TEI structures above are valid `tei_all`, as separate files or as a single document.

**Decisions**

- **S1** output: separate files. A single document might be added later (C18).
- **S2** layers without a renderer are ignored: this is the way to choose layers.
- **S3** the apparatus is the core layer, because it changes the text, and has its own renderer. All the others are annotations of any sort (e.g. comment), rendered by configuration only.

**Breaking**: the output of TEI stand-off changes (IDs, `app` location, heads). Projects with their own heads and tails keep them.

## Design: Cadmus Parallel Segmentation (C5)

Status: **implemented** on 2027-01-01.

**Causes.** The text of each version is merged into a tree with a branch for each variant, and the renderer then has to rebuild the segments by comparing nodes at the same level. This loses lines, sources, and the base text; and tags leak between branches, so that the text of a version cannot be reliably got from the tree.

**Core idea: start from the linear tree.** In TEI, parallel segmentation is an embedded apparatus where each witness is found in each `app`. The embedded apparatus is already correct (lines, single `lem`, full readings, details, valid TEI): so, share its code, and just add to each `lem` the witnesses which are not in any other reading of that `app`.

**Steps**

1. The parallel renderer uses the same code of the embedded one, plus the implicit witnesses in `lem@wit`. Witnesses are collected from all the apparatus entries of the item.
2. A witness having just a note, without a reading, is implicit too.
3. A witness in more entries of the same fragment (e.g. before and after correction) stays in each of them, with its `witDetail`.
4. The `app-parallel` filter is no more required. Existing configurations including it still work: the renderer uses the first branch of the tree, which is the base text.
5. `WitReplacements` and `AuthReplacements` (e.g. treating O1 as O) move from the filter to the renderer, as the filter's output is no more used for sources.
6. The sample declares `<variantEncoding method="parallel-segmentation" location="internal"/>`.

**Prototype** (outside the repositories): in 3,000 random texts, the text of each of the 8,817 witness versions was got exactly from the TEI output, always finding the witness once in each `app`; 500 outputs were all valid `tei_all`. With the current filter, 547 of 4,584 versions (single line texts only) are wrong. The first branch of the merged tree always was the base text, also for binary trees.

**Decisions**

- **P1** implicit witnesses agree with the base text by default. `NoImplicitWitnesses` turns this off; `Witnesses`, or context data `witnesses` for each item, provide the full list.
- **P2** authors are listed only where they have a reading.
- **P3** the `app-parallel` filter is kept for custom components, with its limits documented (C23).

The user described the intended use of the apparatus: the base text is the established critical text; entries record discarded variants (from witnesses, or conjectures), or are notes with any sort of comment. So, a note is never a reading.

**Breaking**: the output of parallel segmentation changes (`wit`, `resp`, `n`, lines, `lem`).

## Design: Combined Readings (C28)

Status: **implemented** on 2027-01-01 (`ApparatusVariantBuilder`).

**Cause.** Each entry is rendered on its own, with the base text around its subrange. So, when a witness has variants for different words in entries of the same fragment, it is in more readings, each with only one of its variants, and none of them is its text. In parallel segmentation the text of that witness cannot be rebuilt.

**Core idea: first get the readings, then render them.** A new component (in `Cadmus.Export`, next to `ApparatusReading`) gets from a fragment and its text the list of its readings: each has its text, the entries it comes from, and its witnesses. `TeiAppHelper` renders readings rather than entries, so that the three TEI outputs share the same logic.

**Rule.** The entries of a witness in a fragment are combined into a single reading when:

1. all have a usable subrange;
2. their subranges have no word in common (else they are alternatives, e.g. before and after correction);
3. the note of the witness is the same in all of them (usually none), and so is the tag of the entries.

In any other case nothing changes: the witness stays in each reading.

**Effects**

- Entries which are accepted, or equal to the base text, add nothing to the combined reading: so a witness is no longer both in `lem` and in a `rdg`.
- Witnesses sharing the same set of variants share the same `rdg`. Its `n` lists the original entries (e.g. `n="1 2"`), and it has all their notes.
- An entry left without witnesses and authors is not rendered by itself, as its variant is in the combined readings. It is kept when it is the lemma, or when it is equal to the base text and has a note, which would be lost.
- Fragments without subranges are never changed.

**Example**: text `de nominibus dubiis`; entry 1 is `a` for word 1 (A, B), entry 2 is `dubii` for word 3 (A, C):

```xml
<app>
  <lem>de nominibus dubiis</lem>
  <rdg n="1" wit="#B">a nominibus dubiis</rdg>
  <rdg n="1 2" wit="#A">a nominibus dubii</rdg>
  <rdg n="2" wit="#C">de nominibus dubii</rdg>
</app>
```

**Prototype** (outside the repositories, rendering with the current parallel segmentation): in 3,000 random fragments there were 11,244 witness texts, 7,788 of them from witnesses with more entries. Currently, each of these 7,788 witnesses is in more readings of the same `app`; with the rule, every witness is in a single reading, having exactly its text. The 236 fragments where no witness has more entries were unchanged, and 500 outputs of 500 are valid `tei_all`. The random data had no notes, tags, or authors.

**Decisions**

- **R1** witnesses with different notes: not combined, because a note is free text, and might tell that a variant was corrected (e.g. `a.c.`), so that the two variants never were together in the text.
- **R2** authors: not combined, because conjectures on different words might be independent proposals, and each of them is right also on its own.

**Breaking**: only for fragments where a witness has more entries with subranges.
