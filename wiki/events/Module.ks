@prefix arch: <http://bit-wizards.nl/arch/> .
@prefix table: <http://bit-wizards.nl/giki/table/> .
@prefix eventtype: <clr:/Common/FfAdmin.Common/EventType/> .
@prefix common: <clr:/Common/FfAdmin.Common/> .
@prefix ff: <http://giveforgood.world/ff/> .
@prefix diagram: <http://bit-wizards.nl/giki/diagram/> .
@prefix plantuml: <http://bit-wizards.nl/giki/plantuml/> .

@fun check_event this(?enum, ?class) {
    enum = this | extract { ?enum a arch:Field ;
        arch:fieldType common:EventType . }
    class = this | extract { ?class a arch:Class ;
        arch:inherits common:Event}
    verify enum is not empty message "Event type does not exist."
    verify class is not empty message "Event class does not exist."
    check_event = enum | merge class
} .

@fun check_event_properties this(?cls, assumptions) {
    props = this 
        | extract { 
            ?cls arch:hasProperty ?p. 
            optional { ?p rdfs:label ?lbl . } }
            where { not { ?p arch:modifier arch:Static } }

    verify props 
        each { [arch:hasProperty ?p] . optional { ?p rdfs:label ?lbl . } }
        has { from(assumptions) { [arch:hasProperty ?p ] } } 
        message "Property `{?lbl|?p}` is not documented"
    verify assumptions 
        each { [arch:hasProperty ?p] } 
        has { from(props) { [arch:hasProperty ?p ] } } 
        message "{?p} does not exist"
    
    check_event_properties = {}

} .

@fun assert_default_descriptions this() {
    assert_default_descriptions = this | assert {
        <clr:/System.Private.CoreLib/System/String> rdfs:label "String" .
        <clr:/System.Private.CoreLib/System/Decimal> rdfs:label "Decimal".
        <clr:/System.Private.CoreLib/System/DateTimeOffset> rdfs:label "DateTime (ISO-8601)".
    }
} .

@fun event_table this(?cls) {
    tabledef = {  _:t a table:Table ;
        table:order [table:property arch:definitionOrder];
        table:columns (
            [table:property rdfs:label ;
            rdfs:label "Field" ;
            table:format table:Markdown ;
            table:template "`{value}`" ] 
            [table:property ff:cstype ;
            rdfs:label "Type" ] 
            [table:property ff:description ;
            rdfs:label "Description" ] 
            [table:property ff:value ;
            rdfs:label "Value" ;
            table:format table:Markdown ] 
        ) .
    }

    tsprop = this
        | extract {
            <clr:/Common/FfAdmin.Common/Event/Timestamp> a arch:Property ;
                rdfs:label ?lbl ;
                arch:propertyType ?pt .
        }
        | infer { ?cls arch:hasProperty ?p }
        where { ?p a arch:Property }

    event_table = this
        | assert_default_descriptions()
        | merge tsprop
        | extract { ?cls arch:hasProperty ?p.
            ?p a arch:Property ;
            rdfs:label ?pname .
            optional { ?p arch:modifier ?s . } .
            optional { ?p arch:propertyType ?pt . ?pt rdfs:label ?ptl . } .
            optional { ?p arch:definitionOrder ?defOrder . }
        }
            where { not { ?p arch:modifier arch:Static } }
        | retract { <clr:/Common/FfAdmin.Common/Event/Timestamp> arch:definitionOrder ?o }
        | assert { <clr:/Common/FfAdmin.Common/Event/Timestamp> arch:definitionOrder -1 }
        | merge tabledef
        | infer { ?t table:rows ?p. ?p ff:cstype ?pt. }
           where { ?p a arch:Property. ?p arch:propertyType/rdfs:label ?pt . ?t a table:Table . }
        | assert {
            <clr:/Common/FfAdmin.Common/Event/Timestamp> ff:description "The timestamp of the event" .
        }
} .



@fun documented_event_table this(?cls, docs) {
    assumptions = docs | infer { ?cls arch:hasProperty ?p } where { ?p ff:description ?d }
    _ = this | check_event_properties(?cls, assumptions)
    documented_event_table = this
        | event_table(?cls)
        | merge docs
} .

@fun check_event_type_descriptions this(docs) {
    types = this | extract { common:EventType arch:hasField ?e . ?e rdfs:label ?lbl . }

    verify types each { ?e rdfs:label ?lbl } has { from(docs) { ?e ff:description ?d } } message "Event type `{?lbl}` is not described"
    verify docs each { ?e ff:description ?d } has { from(types) { ?e rdfs:label ?lbl } } message "{?e} is described, but is not an event type"

    check_event_type_descriptions = {}
} .

@fun event_type_table this(docs) {
    tabledef = {  _:t a table:Table ;
        table:order [table:property rdfs:label];
        table:columns (
            [table:property rdfs:label ;
            rdfs:label "Type" ;
            table:format table:Markdown ;
            table:template "[{value}](./events/{value})" ]
            [table:property ff:description ;
            rdfs:label "Description" ;
            table:format table:Markdown ]
        ) .
    }

    event_type_table = this
        | extract { common:EventType arch:hasField ?e .
            ?e rdfs:label ?lbl .
            optional { ?e arch:definitionOrder ?o } }
        | merge docs
        | merge tabledef
        | infer { ?t table:rows ?e }
           where { ?e ff:description ?d . ?t a table:Table }
} .

@fun filter_labels this(?str) {
    filter_labels = this
        | extract { ?f rdfs:label ?lbl }
        where { filter(regex(?lbl,?str)) }
}.


# The models that process an event, and the models that build on those: the diagram of what an event can affect.
# A model processes an event when it, or a type nested in it (its processor), depends on the event class. A model builds on another
# one when it depends on it. Everything comes from the code graph, so the diagram cannot drift from the code.
@fun event_impact this(?evt) {
    direct = this
        | construct {
            <urn:giki:impact> a diagram:Diagram ;
                rdfs:label ?title ;
                diagram:direction diagram:LeftToRight ;
                diagram:contains ?evt, ?m ;
                diagram:edge _:e .
            ?evt a diagram:Node ;
                rdfs:label ?el ;
                diagram:shape plantuml:Queue .
            ?m a diagram:Node ;
                rdfs:label ?ml ;
                diagram:shape diagram:Cylinder ;
                diagram:link ?mp .
            _:e diagram:source ?evt ;
                diagram:target ?m .
        } where {
            ?evt rdfs:label ?el .
            ?m a arch:Class ;
                arch:inAssembly <clr:/Calculator> ;
                rdfs:label ?ml ;
                arch:implements [ a arch:GenericType ;
                    arch:genericDefinition <clr:/Calculator.Core/FfAdmin.Calculator/IModel%601> ;
                    arch:hasTypeArgument [ arch:typeArgumentType ?m ] ] .
            ?mp <http://schema.org/about> ?m .
            ?m arch:hasNestedType* ?t .
            ?t arch:dependsOn ?evt .
            bind (concat("Models affected by ", ?el) as ?title)
        }

    derived = this
        | construct {
            <urn:giki:impact> diagram:contains ?n ;
                diagram:edge _:e .
            ?n a diagram:Node ;
                rdfs:label ?nl ;
                diagram:shape diagram:Cylinder ;
                diagram:link ?np .
            _:e diagram:source ?m ;
                diagram:target ?n ;
                diagram:lineStyle diagram:Dashed .
        } where {
            ?m a arch:Class ;
                arch:inAssembly <clr:/Calculator> ;
                arch:implements [ a arch:GenericType ;
                    arch:genericDefinition <clr:/Calculator.Core/FfAdmin.Calculator/IModel%601> ;
                    arch:hasTypeArgument [ arch:typeArgumentType ?m ] ] .
            ?m arch:hasNestedType* ?t .
            ?t arch:dependsOn ?evt .
            ?n a arch:Class ;
                arch:inAssembly <clr:/Calculator> ;
                rdfs:label ?nl ;
                arch:implements [ a arch:GenericType ;
                    arch:genericDefinition <clr:/Calculator.Core/FfAdmin.Calculator/IModel%601> ;
                    arch:hasTypeArgument [ arch:typeArgumentType ?n ] ] .
            ?np <http://schema.org/about> ?n .
            ?n arch:hasNestedType* ?tmp . ?tmp arch:dependsOn ?m .
            filter (?n != ?m)
        }

    event_impact = direct | merge derived
} .
