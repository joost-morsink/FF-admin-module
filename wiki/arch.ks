# Building blocks for diagram/ks blocks that draw the ArchiMate model of the wiki (the .metayaml files and the front matter of pages).
#
# A diagram is a column of rows. A row is a list of elements (and boxes), left to right:
#
#     row1 = {( mot:insight mot:transparency )} | createLayer(wiki, <#d>, 1)
#     row2 = {( st:dashboard st:history )} | createGroup(wiki, <#d>, <#platform>, 2, "Give for Good platform")
#     diagram = row1 | merge row2 | createDiagram(<#d>, wiki)
#
# Everything else comes from the model: the captions, the types (and so the ArchiMate look), the links to the pages that describe an
# element, and the arrows: every relationship between two elements that are both in the diagram is drawn.
#
# A box with more than one row is an empty box with rows inside it, and is itself an item of a row of its parent:
#
#     admin = {} | createBox(<#admin>, "Admin module")
#     a1 = {( admin_ui auto_import )} | createLayer(wiki, <#admin>, 1)
#     r2 = {( website <#admin> )} | createLayer(wiki, <#d>, 2)

# Copy the type, caption and page of every element in a list from the model.
@fun addCaptions this(arch) {
    addCaptions = this
        | enhance { ?x rdf:first ?y } with (arch) {
            ?y a ?cls .
            optional { ?y archimate:caption ?l } .
            optional { ?y archimate:describedBy ?page } .
        }
} .

# Show the captions of elements and arrows: without the spaces around a line break, and a link [[page text]] as its text
# (a label cannot hold a link; an arrow links to the page instead).
@fun showCaptions this() {
    showCaptions = this
        | infer { ?x diagram:markup ?m }
          where { ?x archimate:caption ?l .
                  bind (replace(replace(?l, " *(\\\\n) *", "$1"), "\\[\\[\\S+ ([^\\]]+)\\]\\]", "$1") as ?m) }
        | infer { ?x diagram:link ?page }
          where { ?d diagram:edge ?x . ?x archimate:caption ?l .
                  filter (contains(?l, "[["))
                  bind (replace(?l, "^.*\\[\\[(\\S+)[ \\]].*$", "$1") as ?page) }
} .

# A row of elements (a list) in a diagram or box, at row ?row of it.
@fun createLayer this(arch, ?parent, ?row) {
    createLayer = this
        | infer { ?parent diagram:contains mint layer(?parent, ?row) .
                  mint layer(?parent, ?row) a diagram:Layer ; diagram:row ?row ; diagram:horizontalAlignment diagram:AlignCenter ; diagram:contains ?y . }
          where { ?y rdf:first [] ; rdf:rest [] . not { [] rdf:rest ?y } }
        | addCaptions(arch)
} .

# An empty box (a group with a label). Fill it with createLayer(wiki, ?group, n) and put it in a row of its parent.
@fun createBox this(?group, ?label) {
    createBox = this | merge ({ ?group a diagram:Group ; rdfs:label ?label . })
} .

# A box with one row of elements in it, at row ?row of its parent.
@fun createGroup this(arch, ?parent, ?group, ?row, ?label) {
    createGroup = this
        | createLayer(arch, ?group, 1)
        | merge ({ ?parent diagram:contains ?group . ?group diagram:row ?row . })
        | createBox(?group, ?label)
} .

# The relationships of type ?rel between elements that are both in a list of the diagram.
@fun arrows this(arch, ?rel) {
    arrows = this
        | enhance { ?tc rdf:first ?d . ?sc rdf:first ?b }
          with (arch) {
            ?x a ?rel ;
               a ?cls ;
               archimate:source ?b ;
               archimate:target ?d .
            optional { ?x archimate:caption ?caption . } .
            optional { ?x diagram:markup ?m . } .
          }
        | infer { ?dg diagram:edge ?x . } where { ?x a ?rel . ?dg a diagram:Diagram }
} .

@fun archiArrows this(arch) {
    archiArrows = this | arrows(arch, archimate:Relationship)
} .

# The look of every ArchiMate diagram of this wiki.
@fun archStyle this() {
    archStyle = this
        | merge (load "/archimate-styles.ttl")
        | assert {
            <urn:arch:edges> a diagram:Style ;
                diagram:appliesTo diagram:Edge ;
                diagram:routing diagram:Straight .
          }
} .

# The diagram ?diagram with the rows in this (merged layers, groups and boxes), the arrows of the model and the look.
@fun createDiagram this(?diagram, arch) {
    createDiagram = this
        | merge ({ ?diagram a diagram:Diagram })
        | archiArrows(arch)
        | showCaptions()
        | archStyle()
} .
