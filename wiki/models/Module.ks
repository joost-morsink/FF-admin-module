@prefix arch: <http://bit-wizards.nl/arch/> .
@prefix rdfs: <http://www.w3.org/2000/01/rdf-schema#> .
@prefix diagram: <http://bit-wizards.nl/giki/diagram/> .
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
