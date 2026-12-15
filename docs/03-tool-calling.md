# 3. Tool calling with live machine data

Goal: the agent reads current sensor values through a function the API runs, and compares them
with the documented limits.

Code: `IndustrialAI.Assistant.Api/Machines/MachineDataService.cs`, the loop in
`IndustrialAI.Assistant.Api/Program.cs`, the tool in `agent/machine-tool.json`.

## The function

`get_machine_status(machineId: int)` returns temperature (°C), coolant flow (L/min) and vibration
(mm/s). `MachineDataService` simulates machines 1 to 5. Machine 3 runs hot (86.4 °C, 12.3 L/min),
and machine 4 vibrates (7.4 mm/s). An unknown ID returns an error object, not an exception.

The schema is strict, with one required integer and `additionalProperties: false`.

## The loop

1. The first response may contain `FunctionCallResponseItem`s instead of an answer.
2. The API runs each call (switch on `FunctionName`) and creates
   `ResponseItem.CreateFunctionCallOutputItem(callId, json)`.
3. It sends the outputs back with `PreviousResponseId = response.Id`.
4. It repeats until the response has no function calls. More than 5 rounds return HTTP 502.

An unknown machine, an unknown function or invalid arguments go back to the model as error JSON, so
the agent can say that a machine does not exist.

## Steps

1. Start the API.
2. Ask "Why is machine 3 overheating?". The response contains a `get_machine_status` call with
   `{"machineId":3}`, the values 86.4 and 12.3 in the answer and the 90 °C limit from
   `machine-3-manual.txt`.
3. Ask "What is the status of machine 7?". The tool returns `Machine 7 not found`, and the answer
   says so without inventing values.

## What the instructions need

A tool alone was not enough. Without explicit instructions, the agent did not call the tool and
answered from the manuals. With a rule for the tool only, it called the tool and skipped File
Search. `agent/instructions.txt` requires both for every question about a specific machine. Live
values come from `get_machine_status`, limits from that machine's manual.

## Test values

The first values for machine 3 were 88 °C and 11 L/min. The same numbers are in
`temperature-alarm-history.txt`, so a correct answer did not prove that the agent called the tool.
Test values must exist only in the live data.
