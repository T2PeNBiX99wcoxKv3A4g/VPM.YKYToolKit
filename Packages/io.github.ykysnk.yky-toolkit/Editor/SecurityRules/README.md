# Package Security Rules

Package security rules are JSON files with **one rule per file**. Built-in rules live in
`Editor/SecurityRules/Builtin/*.json` and are always loaded. Project rules live in
`UserSettings/YKYToolkit/SecurityRules/*.json`; all `*.json` files in that folder are loaded as
project rules.

Rule links are saved globally across projects, but downloading/installing a network rule writes the
file into the current project's `UserSettings/YKYToolkit/SecurityRules` folder and records it in
`UserSettings/YKYToolkit/PackageSecurityRules.installed.json`. Files in the project rules folder
that are not registered as a currently linked network download (for example after removing a link,
clearing settings, or copying files manually) are still loaded as **local** rules. The legacy
combined file `UserSettings/YKYToolkit/PackageSecurityRules.json` is still loaded as legacy local
rules so existing custom rules are not lost.

## Rule schema (v1)

```json
{
  "schema": 1,
  "id": "cs.example-rule",
  "category": "Execution",
  "severity": "Warning",
  "title": "Example rule",
  "description": "Shown in the Security Check panel.",
  "match": {
    "extensions": [".cs", ".csx"],
    "notExtensions": [".txt"],
    "pathRegex": "(^|/)Folder/",
    "fileNameRegex": "^Evil",
    "minBytes": 0,
    "maxBytes": 0,
    "conditions": [
      {
        "type": "regex",
        "scope": "text",
        "pattern": "ExampleDangerousApi",
        "ignoreCase": true,
        "multiline": false,
        "dotAll": false,
        "stripComments": true,
        "wholeText": false
      }
    ]
  }
}
```

Top-level fields:

- `schema`: must be `1` (missing/0 is treated as v1).
- `id`: unique rule id. Project rules override built-in/legacy rules with the same id.
- `category`, `severity`: `severity` is `Info`, `Warning`, `High` or `Critical`.
- `title` / `description`: literal display text, or localization keys (built-in rules use
  `titleKey` / `descriptionKey`, which take precedence).
- `disabled`: optional boolean; `true` keeps the rule in the folder but skips it while scanning.
- `match`: required object describing when the rule triggers.

`match` metadata fields (all optional, AND combined):

- `extensions`: array of extensions (`".cs"` or `"cs"`); omitted or empty means any extension,
  `"*"` is a wildcard.
- `notExtensions`: array of excluded extensions.
- `pathRegex`: regular expression tested against the normalized package path.
- `fileNameRegex`: regular expression tested against the file name.
- `minBytes` / `maxBytes`: file size bounds (asset byte length).

`match.conditions`: optional array of content conditions. If omitted or empty the rule is a
metadata-only rule and triggers once per matching file (for example, file-type rules). When present,
**all** conditions must match before the rule triggers.

Supported condition types:

### Regex condition

```json
{
  "type": "regex",
  "scope": "text",
  "pattern": "...",
  "ignoreCase": true,
  "multiline": false,
  "dotAll": false,
  "stripComments": true,
  "wholeText": false
}
```

- `scope`: `"text"` checks decoded UTF-8 file text; `"strings"` checks ASCII/UTF-16LE strings
  extracted from binary files.
- `ignoreCase`, `multiline`, `dotAll` map to the standard regex options.
- `stripComments`: for `.cs`/`.csx` files, strips C# comments before matching.
- `wholeText`: `false` (default) matches line by line and reports each matching line; `true`
  matches the full text once. Multiline/dotAll options or a pattern containing a newline also use
  whole-text matching.
- `negate`: `true` makes the condition pass when the pattern is **not** found.

### Hex / byte condition

```json
{
  "type": "hex",
  "hex": "4D 5A",
  "offset": 0,
  "anywhere": false,
  "negate": false
}
```

- `hex`: hex bytes; spaces, `:`, `-`, `_` and a leading `0x` are accepted.
- `offset` (default 0): byte offset when `anywhere` is `false`.
- `anywhere`: `true` searches anywhere in the file.
- `negate`: `true` makes the rule trigger when the bytes are **not** present (for example missing
  executable headers).

Built-in rules use these same fields; inspect the files under `Editor/SecurityRules/Builtin` for
more examples.
