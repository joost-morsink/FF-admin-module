@fun addCaptions this(arch) {
    addCaptions = this
        | enhance { ?x rdf:first ?y  } with (arch) {?y a ?c. ?y archimate:caption ?l}
        | infer { ?x diagram:markup ?c  } where { ?x archimate:caption ?c}
} .
@fun createLayer this(arch, ?parent, ?row) {
    createLayer = { ?parent diagram:contains [
        a diagram:Layer;
        diagram:row ?row;
    ]}
        | merge this
        | infer { ?x diagram:contains ?y }
        where { ?x a diagram:Layer. ?y rdf:first []; rdf:rest [].
            not { [] rdf:rest ?y }
        }
        | addCaptions(arch)
} .
@fun createGroup this(arch, ?diagram, ?row) {
    createGroup = { ?diagram diagram:contains
        [a diagram:Group;
        diagram:row ?row;
        diagram:contains [a diagram:Layer]].
    }
    | merge this
    | infer { ?x diagram:contains ?y }
    where { ?x a diagram:Layer. ?y rdf:first []; rdf:rest [].
        not { [] rdf:rest ?y }
    }
    | addCaptions(arch)
} .
@fun arrows this(arch, ?rel){
    arrows = layer1 | merge layer2
    arrows = this | enhance { ?c rdf:first ?d. ?a rdf:first ?b }
        with(arch) {
            ?x a ?rel;
            a ?cls;
            archimate:source ?b;
            archimate:target ?d.
            optional { ?x archimate:caption ?c. }.
            optional { ?x diagram:markup ?m .} .
        }
        | infer {
            ?d diagram:edge ?x .
        } where { ?x a ?rel. ?d a diagram:Diagram }
}.
@fun archiArrows this(arch) {
    archiArrows = this | arrows(arch, archimate:Relationship)
} .
@fun createDiagram this(?diagram, layers, arch, style) {
    createDiagram = { ?diagram a diagram:Diagram }
        | merge layers
        | archiArrows(arch)
        | merge style
} .
