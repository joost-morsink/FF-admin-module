@prefix arch: <http://bit-wizards.nl/arch/> .
@prefix rdfs: <http://www.w3.org/2000/01/rdf-schema#> .
@prefix diagram: <http://bit-wizards.nl/diagram/> .
@prefix plantuml: <http://bit-wizards.nl/giki/plantuml/> .
@prefix schema: <http://schema.org/> .

# The diagram of what feeds a model: the events that it processes (a queue each) and the models that it builds on (dashed). The reverse of
# event_impact in events/Module.ks. A model processes an event when it, or a type nested in it (its processor), depends on the event class.
# Run it on the code graph merged with the wiki's: the first for the dependencies, the second for the pages that the elements link to.
@fun model_impact this(?mdl) {
    events = this
        | construct {
            <urn:giki:impact> a diagram:Diagram ;
                rdfs:label ?title ;
                diagram:direction diagram:LeftToRight ;
                diagram:contains ?mdl, ?evt ;
                diagram:edge _:e .
            ?mdl a diagram:Node ;
                rdfs:label ?ml ;
                diagram:shape diagram:Cylinder .
            ?evt a diagram:Node ;
                rdfs:label ?el ;
                diagram:shape plantuml:Queue ;
                diagram:link ?ep .
            _:e diagram:source ?evt ;
                diagram:target ?mdl .
        } where {
            ?mdl rdfs:label ?ml .
            ?mdl arch:hasNestedType* ?t .
            ?t arch:dependsOn ?evt .
            ?evt arch:inherits <clr:/Common/FfAdmin.Common/Event> ;
                rdfs:label ?el .
            ?ep schema:about ?evt .
            bind (concat("What feeds ", ?ml) as ?title)
        }

    models = this
        | construct {
            <urn:giki:impact> diagram:contains ?u ;
                diagram:edge _:e .
            ?u a diagram:Node ;
                rdfs:label ?ul ;
                diagram:shape diagram:Cylinder ;
                diagram:link ?up .
            _:e diagram:source ?u ;
                diagram:target ?mdl ;
                diagram:lineStyle diagram:Dashed .
        } where {
            ?mdl arch:hasNestedType*/arch:dependsOn ?u .
            ?u a arch:Class ;
                arch:inAssembly <clr:/Calculator> ;
                rdfs:label ?ul ;
                arch:implements [ a arch:GenericType ;
                    arch:genericDefinition <clr:/Calculator.Core/FfAdmin.Calculator/IModel%601> ;
                    arch:hasTypeArgument [ arch:typeArgumentType ?u ] ] .
            ?up schema:about ?u .
            filter (?u != ?mdl)
        } 
        | assert  {   
            ?mdl a diagram:Node ;
            diagram:shape diagram:Cylinder . <urn:giki:impact> a diagram:Diagram ; diagram:contains ?mdl. }

    model_impact = events | merge models
} .

# The dependencies between the models of the calculator: an arrow from a model to every model that uses it. Processed models are cylinders
# (partitioned ones red), calculated models (an IModelCalculator, not cached) yellow boxes. Only the models that a page is about are drawn
# (superseded ones without a page are left out), and each links to its page.
# Run it on the code graph merged with the wiki's, like model_impact.
@fun model_dependencies this(?d) {
    models = this
        | construct { ?d diagram:contains ?m . ?m a diagram:Node ; rdfs:label ?l . }
          where {
            ?m arch:inAssembly <clr:/Calculator> ; rdfs:label ?l ;
               arch:implements [ arch:genericDefinition ?gd ] .
            [] schema:about ?m .
            filter (?gd in (<clr:/Calculator.Core/FfAdmin.Calculator/IModel%601>,
                            <clr:/Calculator.Core/FfAdmin.Calculator/IModel%603>,
                            <clr:/Calculator.Core/FfAdmin.Calculator/IModelCalculator%602>))
          }
    look = this
        | construct { ?m diagram:shape diagram:Cylinder } where {
            from (models) { ?d diagram:contains ?m }
            not { ?m arch:implements [ arch:genericDefinition <clr:/Calculator.Core/FfAdmin.Calculator/IModelCalculator%602> ] }
          }
        | merge (this | construct { ?m diagram:fill "light-dark(#ffcccc, #4a1f1f)" } where {
            from (models) { ?d diagram:contains ?m }
            ?m arch:implements [ arch:genericDefinition <clr:/Calculator.Core/FfAdmin.Calculator/IModel%603> ] .
            not { ?m arch:implements [ arch:genericDefinition <clr:/Calculator.Core/FfAdmin.Calculator/IModel%601> ] }
          })
        | merge (this | construct { ?m diagram:fill "light-dark(#ffffcc, #4a4a12)" } where {
            from (models) { ?d diagram:contains ?m }
            ?m arch:implements [ arch:genericDefinition <clr:/Calculator.Core/FfAdmin.Calculator/IModelCalculator%602> ] .
          })
    links = this
        | construct { ?m diagram:link ?p } where { from (models) { ?d diagram:contains ?m } ?p schema:about ?m . }
    edges = this
        | construct { ?d diagram:edge mint dependency(?u, ?m) . mint dependency(?u, ?m) diagram:source ?u ; diagram:target ?m . }
          where {
            from (models) { ?d diagram:contains ?m . ?d diagram:contains ?u }
            ?m arch:hasNestedType*/arch:dependsOn ?u .
            filter (?u != ?m)
          }
    model_dependencies = models | merge look | merge links | merge edges
        | merge ({ ?d a diagram:Diagram })
        | assert { <urn:models:edges> a diagram:Style ; diagram:appliesTo diagram:Edge ; diagram:routing diagram:Curved . }
} .
