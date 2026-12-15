# Network measurements

Generated from recorded CSV only. N/A is missing data, never zero. p95 uses nearest rank. Rate means are weighted by actual interval duration; p95 uses interval samples. Input latency uses all events from companion *_input.csv (CPU LateUpdate proxy, not display hardware latency).

Mirror bytes exclude transport headers. Transport callbacks count payload batches, not UDP datagrams/retransmissions. UDP packets and observed loss remain N/A without another measurement source. Host Mirror totals include local loopback; do not divide them by player count to claim per-client traffic.

**PENDING: no gameplay measurement files. Stage 2 and NFR-03 are not accepted.**

## Laboratory load measurements, 12.12.2026

[Lab08 tables](../Labs/Lab08/results.md): 20 complete configurations, 660 raw CSV files, dedicated server and 10 separate clients, three captures ≥60 s after warmup. Protocol 20 / build 8c09517ba0114802b8478b73343492b3, uncommitted workspace. At 100 targets / 30 Hz, mean client Mirror input is 69,686 B/s for float/all and 57,678 B/s for half/all (−17.232%). Distance: −87.797%; grid: −85.618%; half/grid: −86.561%. These are load-scene loopback measurements; gameplay/AR NFR-03 acceptance remains pending. Load-table means use interval samples; source and CPU/GC/FPS limits are documented in Lab08.
