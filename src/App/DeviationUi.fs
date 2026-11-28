/// Views for the deviation workflow: raised → assessed (supervisor) → closed (QA).
module Mes.DeviationUi

open Falco.Markup
open Mes.Domain
open Mes.Ui

let deviationsPage () =
    let all = Store.deviations () |> List.sortByDescending (fun d -> d.RaisedAt)
    let count s = all |> List.filter (fun d -> d.Status = s) |> List.length
    layout "Deviations" None [
        Elem.section [ cls "card" ] [
            Elem.h1 [] [ txt "Deviations" ]
            Elem.p [ cls "muted" ] [
                txt "An out-of-specification reading can be recorded under a deviation. The run is held until a supervisor assesses it; QA then closes it. A batch record cannot be released while any of its deviations is open."
            ]
            Elem.p [] [
                pill "bad" $"{count AwaitingAssessment} awaiting assessment"
                pill "warn" $"{count Assessed} awaiting QA closure"
                pill "ok" $"{count Closed} closed"
            ]
        ]
        Elem.section [ cls "card" ] [
            if all.IsEmpty then Elem.p [ cls "muted" ] [ txt "No deviations have been raised." ]
            else
                Elem.table [] [
                    Elem.thead [] [ Elem.tr [] [ for h in [ "ID"; "Run"; "Step"; "Reading"; "Value"; "Spec"; "Raised"; "Status" ] do Elem.th [] [ txt h ] ] ]
                    Elem.tbody [] [
                        for d in all do
                            Elem.tr [] [
                                Elem.td [] [ Elem.a [ Attr.href (deviationUrl d.Id) ] [ Elem.strong [] [ txt d.Id ] ] ]
                                Elem.td [] [ Elem.a [ Attr.href ("/run/" + d.RunId) ] [ txt d.RunId ] ]
                                Elem.td [] [ txt (match d.Step.Batch with Some b -> $"B{b} · {d.StepTitle}" | None -> d.StepTitle) ]
                                Elem.td [] [ txt d.Draft.FieldLabel ]
                                Elem.td [ cls "num" ] [ txt $"%g{d.Draft.Value} {d.Draft.Unit}" ]
                                Elem.td [] [ txt d.Draft.Spec ]
                                Elem.td [] [ txt (Fmt.dt d.RaisedAt) ]
                                Elem.td [] [ deviationStatusPill d ]
                            ]
                    ]
                ]
        ]
    ]

let private row (label: string) (content: XmlNode) =
    Elem.tr [] [ Elem.th [] [ txt label ]; Elem.td [] [ content ] ]

let private signedLine (s: Signature) =
    txt $"{s.PersonName} ({s.PersonId}) at {Fmt.dts s.SignedAt}"

let private radio (st: FormState) (name: string) (value': string) (label: string) (hint: string) =
    Elem.label [ cls "choice" ] [
        Elem.input ([ Attr.type' "radio"; Attr.name name; Attr.value value' ] @ bool "checked" (value st name = value'))
        Elem.span [] [ Elem.strong [] [ txt label ]; Elem.br []; Elem.span [ cls "muted small" ] [ txt hint ] ]
    ]

let private fieldBlock (st: FormState) (key: string) (content: XmlNode list) =
    Elem.div [ cls (if hasError st key then "field invalid" else "field") ] (content @ [ errorFor st key ])

let private assessmentForm (d: Deviation) (st: FormState) =
    let eligible =
        Data.people
        |> List.filter (fun p -> List.contains Supervisor p.Roles && not (d.RaisedBy |> List.exists (fun s -> s.PersonId = p.Id)))
    Elem.form [ Attr.method "post"; Attr.action (deviationUrl d.Id + "/assess"); cls "card"; Attr.create "autocomplete" "off" ] [
        Elem.h2 [] [ txt "Supervisor assessment" ]
        Elem.p [ cls "muted" ] [ txt "Must be a supervisor who did not sign the step that raised the deviation." ]
        fieldBlock st "severity" [
            Elem.p [ cls "note" ] [ txt "Severity" ]
            radio st "severity" "Minor" "Minor" "Unlikely to affect quality; excursion small and explained"
            radio st "severity" "Major" "Major" "Could affect quality; needs investigation before release"
            radio st "severity" "Critical" "Critical" "Likely to affect quality or safety; the step must be repeated"
        ]
        fieldBlock st "decision" [
            Elem.p [ cls "note" ] [ txt "What happens to the step" ]
            radio st "decision" "ContinueAtRisk" "Continue at risk" "Keep the recorded value and carry on. The batch is at risk until QA closes this deviation."
            radio st "decision" "RepeatStep" "Repeat the step" "Void the step record (kept for audit) and perform the step again with fresh readings."
        ]
        fieldBlock st "rationale" [
            Elem.label [] [
                txt "Rationale"
                Elem.textarea [ Attr.name "rationale"; Attr.rows "3" ] [ txt (value st "rationale") ]
            ]
        ]
        Elem.div [ cls "sigs-grid" ] [ signatureBlock st eligible 0 Validation.assessmentSignOff ]
        Elem.div [ cls "submit" ] [ Elem.button [ Attr.type' "submit"; cls "btn primary big" ] [ txt "Sign assessment" ] ]
    ]

let private closureForm (d: Deviation) (st: FormState) =
    let eligible = Data.people |> List.filter (fun p -> List.contains QA p.Roles)
    Elem.form [ Attr.method "post"; Attr.action (deviationUrl d.Id + "/close"); cls "card"; Attr.create "autocomplete" "off" ] [
        Elem.h2 [] [ txt "QA investigation and closure" ]
        fieldBlock st "cause" [
            Elem.label [] [
                txt "Root-cause category"
                Elem.select [ Attr.name "cause" ] [
                    Elem.option [ Attr.value "" ] [ txt "— select —" ]
                    for c in Deviation.rootCauses do
                        Elem.option ([ Attr.value c ] @ bool "selected" (value st "cause" = c)) [ txt c ]
                ]
            ]
        ]
        fieldBlock st "investigation" [
            Elem.label [] [ txt "Investigation summary"; Elem.textarea [ Attr.name "investigation"; Attr.rows "3" ] [ txt (value st "investigation") ] ]
        ]
        fieldBlock st "capa" [
            Elem.label [] [ txt "Corrective / preventive action (CAPA)"; Elem.textarea [ Attr.name "capa"; Attr.rows "2" ] [ txt (value st "capa") ] ]
        ]
        fieldBlock st "impact" [
            Elem.p [ cls "note" ] [ txt "Product impact" ]
            radio st "impact" "NoImpact" (Deviation.impactName NoImpact) "Batch may be released as far as this deviation is concerned"
            radio st "impact" "PotentialImpact" (Deviation.impactName PotentialImpact) "Release depends on additional testing"
            radio st "impact" "ConfirmedImpact" (Deviation.impactName ConfirmedImpact) "Batch (or affected part) must be rejected"
        ]
        Elem.div [ cls "sigs-grid" ] [ signatureBlock st eligible 0 Validation.closureSignOff ]
        Elem.div [ cls "submit" ] [ Elem.button [ Attr.type' "submit"; cls "btn primary big" ] [ txt "Sign and close deviation" ] ]
    ]

let deviationPage (d: Deviation) (st: FormState) (error: string option) =
    let run = Store.findRun d.RunId
    let stepLink =
        match run with
        | Some r -> Elem.a [ Attr.href (stepUrl r d.Step) ] [ txt (match d.Step.Batch with Some b -> $"Batch {b} · {d.StepTitle}" | None -> d.StepTitle) ]
        | None -> txt d.StepTitle
    layout d.Id run [
        Elem.section [ cls "card" ] [
            Elem.p [ cls "crumb" ] [ txt "Deviation" ]
            Elem.h1 [] [ txt $"{d.Id} — {d.Draft.FieldLabel} out of specification" ]
            Elem.p [] [ deviationStatusPill d ]
            match error with
            | Some e -> Elem.div [ cls "banner err" ] [ txt e ]
            | None -> Text.empty
            match st.Errors |> Map.tryFind "_form" with
            | Some e -> Elem.div [ cls "banner err" ] [ txt e ]
            | None -> Text.empty
            Elem.table [ cls "kv" ] [
                Elem.tbody [] [
                    row "Run" (Elem.a [ Attr.href ("/run/" + d.RunId) ] [ txt d.RunId ])
                    row "Step" stepLink
                    row "Reading" (txt $"{d.Draft.FieldLabel} on {d.Draft.Device}")
                    row "Recorded value" (Elem.strong [ cls "bad" ] [ txt $"%g{d.Draft.Value} {d.Draft.Unit}" ])
                    row "Specification" (txt d.Draft.Spec)
                    row "Source" (
                        match d.Draft.Source with
                        | Auto -> txt "Telemetry"
                        | Manual reason -> pill "warn" $"Manual entry: {reason}"
                    )
                    row "What happened" (txt d.Draft.Description)
                    row "Immediate action" (txt d.Draft.ImmediateAction)
                    row "Raised" (Elem.span [] [ txt (Fmt.dts d.RaisedAt); txt " by "; txt (d.RaisedBy |> List.map (fun s -> s.PersonName) |> String.concat ", ") ])
                ]
            ]
        ]
        match d.Assessment with
        | Some a ->
            Elem.section [ cls "card" ] [
                Elem.h2 [] [ txt "Assessment" ]
                Elem.table [ cls "kv" ] [
                    Elem.tbody [] [
                        row "Severity" (txt (Deviation.severityName a.Severity))
                        row "Decision" (txt (Deviation.decisionName a.Decision))
                        row "Rationale" (txt a.Rationale)
                        row a.By.Label (signedLine a.By)
                    ]
                ]
            ]
        | None -> assessmentForm d st
        match d.Closure, d.Status with
        | Some c, _ ->
            Elem.section [ cls "card" ] [
                Elem.h2 [] [ txt "Closure" ]
                Elem.table [ cls "kv" ] [
                    Elem.tbody [] [
                        row "Root cause" (txt c.RootCause)
                        row "Investigation" (txt c.Investigation)
                        row "CAPA" (txt c.Capa)
                        row "Product impact" (txt (Deviation.impactName c.Impact))
                        row c.By.Label (signedLine c.By)
                    ]
                ]
            ]
        | None, Assessed -> closureForm d st
        | None, _ -> Text.empty
    ]
