# Safe fetch

**Type:** AFK  
**User stories:** 17, 18, 22-24

## Parent

`agents/prds/todo/2026-11-29-collect-and-read.md`

## What to build

All requests to sources go through one module that refuses internal addresses and enforces limits.

## Acceptance criteria

- [x] Loopback, private, link-local, carrier-grade, multicast and unspecified addresses are refused, including IPv4 written as IPv6
- [x] The check holds for names that resolve to such addresses and for every redirect; more than five redirects fail
- [x] A body over 5 MB after decompression and a response over the time limit fail
- [x] Stored validators are sent, and "not modified" is reported as unchanged
- [x] Retry-After is reported and honoured by the collector
- [x] One request at a time per host, at most eight in parallel, and no personal details in any request
- [x] The behaviour is documented under `agents/specs/`

## Blocked by

- Issue 04 (One feed collected and listed)
