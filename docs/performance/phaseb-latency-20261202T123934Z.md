# Phase B latency run

## Reference_Environment
- OS: Microsoft Windows 10.0.19045
- Logical processors: 8
- Memory available to runtime: 63.9 GiB
- Runtime: .NET 10.0.12
- SQL Server: Microsoft SQL Server 2025 (RTM) - 17.0.1000.7 (X64)

## Dataset and workload
- Products: 100; variants: 5000; pieces: 50000
- Concurrent users: 10; iterations per user: 40
- Samples: 3600 (0 failed)

## Results (successful requests, milliseconds)

| Operation | Kind | n | mean | p50 | p95 | p99 | max |
|---|---|---:|---:|---:|---:|---:|---:|
| GET /dashboard | Read | 400 | 10.7 | 9.8 | 23.4 | 29.2 | 70.4 |
| GET /inventory/balances?locationId (page) | Read | 400 | 12.4 | 11.1 | 28.8 | 46.1 | 70.7 |
| GET /inventory/balances?variantId | Read | 400 | 6.9 | 6.1 | 16.6 | 22.3 | 35.3 |
| GET /inventory/movements?variantId | Read | 400 | 82.3 | 79.2 | 148.3 | 171.2 | 252.3 |
| GET /production-batches (page) | Read | 400 | 7.2 | 6.0 | 17.6 | 22.9 | 25.4 |
| GET /production-batches/{id} | Read | 400 | 6.5 | 5.4 | 16.4 | 21.8 | 25.4 |
| GET /sales/{id} | Read | 400 | 9.0 | 6.8 | 22.0 | 29.9 | 45.3 |
| GET /search | Read | 400 | 273.4 | 267.7 | 434.7 | 447.2 | 506.6 |
| POST /inventory/receipts | Mutation | 100 | 44.8 | 34.6 | 105.7 | 213.2 | 259.0 |
| POST /inventory/transfers | Mutation | 100 | 52.3 | 44.4 | 142.7 | 198.7 | 201.6 |
| POST /production-batches | Mutation | 100 | 46.7 | 37.7 | 111.9 | 226.6 | 228.2 |
| POST /sales | Mutation | 100 | 80.7 | 72.9 | 218.9 | 248.9 | 249.3 |

## Target evaluation
- PASS: GET /dashboard: Read p95 23.4 ms meets the < 500 ms target (n=400, max 70.4 ms).
- PASS: GET /inventory/balances?locationId (page): Read p95 28.8 ms meets the < 500 ms target (n=400, max 70.7 ms).
- PASS: GET /inventory/balances?variantId: Read p95 16.6 ms meets the < 500 ms target (n=400, max 35.3 ms).
- PASS: GET /inventory/movements?variantId: Read p95 148.3 ms meets the < 500 ms target (n=400, max 252.3 ms).
- PASS: GET /production-batches (page): Read p95 17.6 ms meets the < 500 ms target (n=400, max 25.4 ms).
- PASS: GET /production-batches/{id}: Read p95 16.4 ms meets the < 500 ms target (n=400, max 25.4 ms).
- PASS: GET /sales/{id}: Read p95 22.0 ms meets the < 500 ms target (n=400, max 45.3 ms).
- PASS: GET /search: Read p95 434.7 ms meets the < 500 ms target (n=400, max 506.6 ms).
- PASS: POST /inventory/receipts: Mutation p95 105.7 ms meets the < 1000 ms target (n=100, max 259.0 ms).
- PASS: POST /inventory/transfers: Mutation p95 142.7 ms meets the < 1000 ms target (n=100, max 201.6 ms).
- PASS: POST /production-batches: Mutation p95 111.9 ms meets the < 1000 ms target (n=100, max 228.2 ms).
- PASS: POST /sales: Mutation p95 218.9 ms meets the < 1000 ms target (n=100, max 249.3 ms).
