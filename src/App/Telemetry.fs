/// Simulated device telemetry. In a real deployment this module would be replaced
/// by adapters reading balances, PLCs and sensors (OPC UA, serial, MQTT...).
module Mes.Telemetry

open System
open System.Collections.Concurrent
open Mes.Domain

type Scenario =
    { Final: decimal
      Noise: decimal
      ArmedAt: DateTime }

type Reading =
    { Status: string // "ok" | "offline" | "unknown"
      Value: decimal
      Display: string
      Stable: bool
      Unit: string }

let private rng = Random()
let private scenarios = ConcurrentDictionary<string, Scenario>()
let private offline = ConcurrentDictionary<string, bool>()

let isOffline device =
    match offline.TryGetValue device with
    | true, v -> v
    | _ -> false

let setOffline device value = offline[device] <- value

let devices = Data.telemetryDevices

let private halfWidth limit =
    match Limit.bounds limit with
    | Some lo, Some hi -> (hi - lo) / 2M
    | _ -> abs (Limit.nominal limit) * 0.05M

/// Prepare the simulated value a reading will settle on. Most of the time it lands
/// inside the limits; roughly one time in eight it lands outside, so the
/// out-of-specification handling can be seen.
let private makeScenario limit =
    let hw = halfWidth limit
    let nominal = Limit.nominal limit
    let outOfSpec = rng.NextDouble() < 0.125
    let sign = if rng.Next 2 = 0 then -1M else 1M
    let offset =
        if outOfSpec then sign * hw * (1.2M + decimal (rng.NextDouble()) * 0.5M)
        else sign * hw * decimal (rng.NextDouble()) * 0.6M
    { Final = nominal + offset
      Noise = hw * 0.04M
      ArmedAt = DateTime.UtcNow }

/// Called when a form renders a reading widget. Keeps an existing scenario unless reset.
let arm (key: string) (limit: Limit) (reset: bool) =
    if reset then scenarios[key] <- makeScenario limit
    else scenarios.GetOrAdd(key, fun _ -> makeScenario limit) |> ignore

let read (channelId: string) (key: string) : Reading =
    match Data.findChannel channelId with
    | None -> { Status = "unknown"; Value = 0M; Display = "—"; Stable = false; Unit = "" }
    | Some ch when isOffline ch.Device -> { Status = "offline"; Value = 0M; Display = "—"; Stable = false; Unit = ch.Unit }
    | Some ch ->
        let jitter n = n * decimal (rng.NextDouble() * 2.0 - 1.0)
        let value, stable =
            match scenarios.TryGetValue key with
            | false, _ -> 0M, true
            | true, s ->
                let t = (DateTime.UtcNow - s.ArmedAt).TotalSeconds
                match ch.Profile with
                | Pour ->
                    // material being added: fast at first, then trickling to the final value
                    let frac = 1.0 - Math.Exp(-t / 1.8)
                    let settling = t < 7.0
                    let v = s.Final * decimal frac + (if settling then jitter (s.Noise * 4M) else 0M)
                    (if t > 7.0 then s.Final else v), not settling
                | Steady -> s.Final + jitter s.Noise, true
        let rounded = Math.Round(Math.Max(0M, value), ch.Decimals)
        { Status = "ok"
          Value = rounded
          Display = rounded.ToString("F" + string ch.Decimals)
          Stable = stable
          Unit = ch.Unit }

/// Forget all simulated scenarios and bring every device back online.
let resetAll () =
    scenarios.Clear()
    offline.Clear()

/// Forget the simulated outcomes for every reading whose scenario key starts with a prefix
/// (used when a step is repeated, so the new attempt gets fresh readings).
let forget (prefix: string) =
    for k in scenarios.Keys |> Seq.filter (fun k -> k.StartsWith prefix) |> Seq.toList do
        scenarios.TryRemove k |> ignore
