# Feature

A generic name=value feature, or just a named feature.

- `name`\* (`string`): the feature's name.
- `value` (`string`): the feature's value.
- `setPolicy` (`FeatureSetPolicy`): what happens when adding this feature to a set. This is a number:
  - 0=`Multiple`: the feature is just added.
  - 1=`Single`: the feature replaces any existing feature with the same name.
  - 2=`SingleFirst`: when adding several features with the same name at once, the first one replaces all the existing ones, and the others are just added.
