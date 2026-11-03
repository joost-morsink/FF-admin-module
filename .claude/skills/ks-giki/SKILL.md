---
name: ks-giki
description: Write, review and run `ks` (Knowledge Script) code and work on Giki wikis. Use when editing .ks files, ```ks / val/ks / diagram/ks / table/ks blocks in Markdown, ks.config.json or .giki/config.json, or when running the `ks` and `giki` tools (ks check/run/format, giki zip/export).
---

# ks and Giki

`ks` is a small language that derives RDF graphs from other graphs and checks them (BitWizards.Knowledge.Scripting).
Giki is a Git-backed Markdown wiki that exposes itself as RDF and runs `ks` inside pages. Use this skill to write correct scripts for both.

In this repo the wiki is the `wiki/` folder (scripts such as `wiki/events/Module.ks`, a `prelude.ks`).

## Core model
- Knowledge = a set of triples. Every step takes knowledge and returns new knowledge. Scripts never mutate: `x = y | step`.
- Steps chain with `|` only. 
- Statements run top to bottom; a name must be defined before it is used. `#` starts a comment.

## Script layout
Directives first, each ending in ` .`, then statements:
```
@prefix ex: <https://example.org/> .
@base <https://example.org/> .
@include "lib/defs.ks" .                  # relative to the including script
@fun name this (?node, other) { name = this | extract { ... } } .   # result = variable named like the function
x = { ex:a a ex:Thing }                   # inline knowledge
y = x | assert { ex:a rdfs:label "A"@en }
verify y ask { ex:a rdfs:label "A"@en }
```
`rdf:`, `rdfs:`, `owl:`, `xsd:` are always known.

## Expressions and steps
- `{ triples }`, `name`, `load "path-or-source-name"`, `expr | step`.
- `assert { triples }`: add concrete triples. NO variables (use infer).
- `infer { template } where { pattern }`: add the template per match. `where` is REQUIRED. Runs once, not to a fixpoint (use `p+`/`p*` for transitive).
- `extract { template } where { pattern }`: keep only the template's triples that match. The result holds ONLY the template triples, so put wanted properties in the template. `where` optional.
- `construct { template } where { pattern }`: new knowledge, only the template.
- `retract { template } [where { pattern }]`.
- `enhance { S } with (src) { T } where { P }`: copy facts from another source.
- `merge name` / `merge (expr)`, `load "path"` as a step, `f(args)` / `call f(args)`.

## Triples and patterns
- Turtle-like: `s p o ; p2 o2 , o3 .`, `a` = rdf:type. Literals: `"x"`, `"x"@nl`, `"1"^^xsd:integer`, `1`, `1.5`, `true`. A bare word is an error: quote strings.
- Variables `?x`. Blank nodes `_:e`, `[ p o ]`. Blank nodes have no stable name across statements; use `mint` when you need a nameable node.
- `mint name(args)`: deterministic IRI from the args (`urn:mint:name:hash`). Variables allowed only inside templates; elsewhere args must be concrete. Makes `infer` idempotent.
- Pattern parts: triples (predicate may be a property path `p/q`, `p|q`, `^p`, `p*`, `p+`, `p?`), `from (expr) { ... }`, `not { }`, `optional { }`, `{ } or { }`, `filter (SPARQL expr)`, `bind (SPARQL expr as ?x)`, `aggregate (...) by (?vars) { pattern }`.
- `bind (?a + 1 as ?b)`: raw SPARQL expression text, like `filter`; `?b` is usable in the rest of the pattern and in the templates.
- `aggregate (count(?o) as ?n, max(?d) as ?latest) by (?s) { ?s p ?o . ... }`: a grouped sub-select (`count`, `sum`, `min`, `max`, `avg`, `sample`, `group_concat`; each ends in `as ?name`). Only the `by` and `as` variables are visible outside the block. A group that matches nothing gives NO row, so no triple derives from it (a count of 0 never shows); without `by` all matches are one group and there is exactly one result, a count of 0 included. Use it for cardinality rules: `infer { ?s ex:n ?n } where { aggregate (count(?o) as ?n) by (?s) { ?s ex:part ?o } }`, then `verify` on `ex:n`.
- Reserved in patterns: filter, from, not, optional, or, mint, each, has, bind, aggregate. `bind(`, `aggregate(` and `filter(` are lexical: a function with such a name cannot be defined or called, so rename it.
- A template triple whose variable is unbound is skipped; wrap in a template `optional { }` for all-or-none.

## verify
```
verify X ask { triples }                 # each missing triple fails
verify X ask not { triples }
verify X is empty | is not empty
verify X equal { ... }
verify X subset of Y
verify X each { ?p a s:DigitalDocument } has { ?p s:name ?n }      # every match of P must match Q
verify X each { ... } has not { ... }
```
Failed verifies are reported (not thrown); unknown variables/functions and syntax errors throw.

## Gotchas
- Directives before statements; `@fun ... } .` ends with a dot.
- `extract` loses everything not in the template.
- Fix unknown-term warnings by checking the spelling against the vocabulary rather than silencing them.
- Namespaces are under `http://bit-wizards.nl/` and end in `/` (e.g. `http://bit-wizards.nl/arch/`).
- Arithmetic and string work is `bind`; there is no iteration or conditional beyond what SPARQL expressions and `aggregate` give (recursion only through functions).

## Configuration
`ks.config.json` (or `.giki/ks.config.json`, `.giki/config.json`) is found by walking up from the script; the first folder with one wins, nothing is merged. Comments and trailing commas are allowed. Paths are relative to the file.
Keys: `sources` (names for `load`), `vocabularies`, `prefixes`, `execute` (scripts run before every script: the preamble), `variables`, and for Giki `wiki` (`base`, `name`, `version`), `export` / `imports`. The VS Code extensions need both *Knowledge Script* and *Giki* installed to know the Giki parts (the variable `wiki`, the Giki prefixes, `.giki/config.json`).

## ks CLI
```sh
ks check file.ks                # parse + analyze
ks format file.ks
ks run file.ks [--format text|github|json|junit|trx|ttl] [--report-file out]   # run from the wiki folder
ks output ...
```
`--format ttl` writes failed validations in the `validation:` vocabulary (http://bit-wizards.nl/ks/validation/); warnings aren't exported by default.
Check `ks --help` for options not listed here.

## In a Giki wiki
- Pages are Markdown. Fenced blocks with `kind/type`:
  - `val/ks` (or `validation/ks`): checks the wiki. Silent when OK; problems are rendered and fail `giki zip` (exit 3).
  - `diagram/ks`: script builds a `diagram:Diagram` graph in variable `diagram`.
  - `table/ks`: script builds a `table:Table` graph in variable `table`. `table/ttl` takes Turtle.
  - Settings go in YAML front matter (`---`) at the top of the block (`result`, `table`, `type`).
- Ambient: variable `wiki` is the read-only graph of the whole wiki. Start with `wiki | extract {...}`. There is NO `load "wiki"` in Giki.
- Pages are `s:DigitalDocument` nodes (`s:name`, `s:mentions`, `s:author`, `s:about`). Prefixes need no declaration: `s` (schema.org), `rdf`, `rdfs`, `xsd`, `diagram`, `plantuml`, `archimate`, `table`.
- `@base` is the page, so `<#d>` is an anchor on the page. `load "x.ttl"` is relative to the page (leading `/` = wiki root). Nothing outside the wiki can be loaded.
- Limits: 5 s per query, 20 s per script including preamble.
- Strict mode checks diagram/archimate/plantuml terms: a typo like `diagram:contain` is a problem, not an empty diagram.
- The `.giki` folder is not content: it holds `config.json`, `prelude.ks`, `flavor.css`, `authors.json`, `errors/` and similar. Preamble = `execute` list; without a config file `.giki/prelude.ks` is used, with a config the `execute` list is the whole truth.
- **A wiki is where `.giki/` is.** A working tree (`--local`, a plain folder, the `local` revision) of a folder without a `.giki` folder is not read at all (it may be any big folder). `--assume-giki` on a `giki` command reads it as a wiki all the same (in the web: `Git:AssumeGiki=true`). Branches and tags are read from git and are not affected.
- **Links:** `[text](wiki:/payments/refunds#part)` names a page by its IRI (path of the topmost wiki, mount paths included, no extension; `wiki:/payments/` is a folder's index) and becomes the relative link from the current page, in the web and in the zip. A page that is not there is a warning (source `link`, code `MissingPage`). `about:/` links are left alone. More link schemes can be added by registering another `ILinkTransformer` (applied in order).
- **Templates** (`template.html`): `$nav$` is the navigation tree of the whole federation, `$nav-section$` the part the page is in; `${author}`, `${authors}`, `${created}`, `${modified}` come from git (explicit front matter wins; `git.metadata` switches it). Error pages are `.giki/errors/{status}.md` and `default.md`.
- **Findings** (`validation:Finding`) say which wiki they are of with `validation:inWiki`; a parent's report holds the findings of all its children. The ready-made roll-up script is `.giki/examples/roll-up.ks` in the federation fixture of the Giki repo (findings per wiki).

Examples:
````ks
```val/ks
verify wiki each { ?p a s:DigitalDocument } has { ?p s:name ?n }
verify wiki each { ?a a archimate:ApplicationComponent } has { ?a rdfs:comment ?c }
```
````
````ks
```diagram/ks
diagram = wiki
    | infer { <#d> diagram:contains ?p . ?p rdfs:label ?n } where { ?p a s:DigitalDocument . ?p s:name ?n }
    | infer { <#d> diagram:edge mint edge(?a, ?b) . mint edge(?a, ?b) diagram:source ?a ; diagram:target ?b }
      where { ?a s:mentions ?b . ?b a s:DigitalDocument }
    | assert { <#d> a diagram:Diagram ; rdfs:label "Pages" ; diagram:direction diagram:LeftToRight }
```
````
````ks
```table/ks
table = wiki
    | infer { <#t> table:rows ?x } where { ?x a archimate:ApplicationComponent }
    | assert {
        <#t> a table:Table ; rdfs:label "Applications" ;
             table:columns [ rdfs:label "Name" ] .   # one column needs no list
      }
```
````
Table vocabulary: `table:columns` (rdf:List), `table:rows`, per column `table:property`, `table:link`, `table:align`, `table:template` (`{value}`, `{link}`), `table:order`.

## giki CLI
```sh
giki zip [--revspec HEAD] [-o out.zip] [--local] [--assume-giki] [-g repo] [--sp subpath] [--problem-report f --problem-format ttl]
giki export [-o x.giki.zip] [--no-site] [--loose] [--deterministic]   # package for importing wikis (plugin Giki.Rdf.Tool)
giki rdf-export [-o wiki.ttl]                                          # the graph of the wiki as Turtle (plugin Giki.Rdf.Tool)
giki ks-host -o giki-host.json                                         # the manifest the Giki VS Code extension gives to the ks one
giki install --package Giki.Rdf.Tool                                   # plugins (--version to pin)
giki plugins list
```
Multi-value options (`--config`, `--set`) go AFTER the command. Exit codes (the same in `giki`, `ks` and `asma`): 0 ok, 1 crash, 2 command could not run (usage error, bad revision, unwritable output, a child wiki that cannot be prepared, a package that cannot be installed), 3 content errors (output is still written; `asma` does not use 3). Warnings never change the code. A pipeline: 0 continue, 3 fail but keep the artifacts and the report, 1 and 2 look at the log. `zip`, `export` and `rdf-export` create the folder of `-o`. Full reference: `Giki.Tool/CI.md` in the Giki repo.
Federation: `imports` in config mounts child wikis; each child's export is a variable named by its import `name` in the parent's scripts. `wiki.base` (absolute IRI ending in `/`) is the wiki's identity. An import entry has `name` and where the child comes from: `repository` (+ `revision`), `path`, `local`, `artifact` (a `.giki.zip` on disk) or `url` (https, or http for localhost; give its `sha256`, otherwise it is downloaded again and whatever the server gives is mounted); plus `mount`, `pages`, `flavor`, `nav`. `sha256` is the hash of the whole zip.
Check `giki zip --help` for options not listed here. `asma analyze` takes a solution, project or folder and writes the code graph (`code.ttl`) to standard output.

## Workflow when asked to write ks
1. Find the config (`ks.config.json` / `.giki/`) and the existing vocabularies and prelude before inventing prefixes or functions.
2. Write the script, then run `ks check` on it. For wiki blocks, run `giki zip --local -o $TMPDIR/x.zip` (or `ks run` from the wiki root) and read the problems.
3. Prefer `verify ... each ... has` for rules, so failures name the offending resource.
4. Report which commands you ran and their output; do not claim a script works without running it.
