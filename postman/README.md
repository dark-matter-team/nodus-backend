# NodiSpace Postman Collection

Regression and negative test suite for `nodus-backend` (`KNU-61`).

## Setup

1. Open Postman and click **Import**.
2. Import all three JSON files from this folder:
   - `NodiSpace.postman_collection.json`
   - `Local.postman_environment.json`
   - `Azure.postman_environment.json`
3. Select the active environment (`NodiSpace - Local` or `NodiSpace - Azure`) in the top-right dropdown to switch `{{baseUrl}}`.

## Running the Suite

- **Standard regression run:** run folders `0` through `6` (and `8. Cleanup` to remove test data).
  - `1. Auth -> Register New User` generates a unique email automatically and stores `accessToken` in collection variables.
  - For local async generation testing without burning AI quota, run the AI service (repository `agent`) with `Agent__Provider=Fake`, point the backend at it (`Ai__BaseUrl=http://localhost:5191`, `Ai__ApiKey=local-dev-key`) and add `Generation__DebugDelaySeconds=10` to the backend.
- **Rate limit checks (`7. Rate Limits`):** run separately via **Collection Runner** with `6–15` iterations so the main regression run does not lock out your IP or user quota.
  - Auth rate limits (`KNU-97`) block repeated login/reset requests with `429`.
  - Generation rate limit blocks after `5` requests per `10 min` with `429`.

## Notes

- `POST /api/v1/generations` requires PR #30 (`KNU-89` PR D) to be merged/deployed. Until then, use `3. Roadmaps -> Legacy Generate Roadmap` to create a roadmap before running folders `4` and `5`.