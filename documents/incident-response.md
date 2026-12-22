# Incident Response Runbook

This runbook is for the on-call engineer when a production service is failing.

## Severity levels

- **SEV1:** The service is down for most customers, or data is being lost. Respond within 5 minutes.
- **SEV2:** A major feature is broken, but the service is up. Respond within 30 minutes.
- **SEV3:** A minor problem with a workaround. Handle it during working hours.

## First 15 minutes

1. Acknowledge the page in the on-call tool.
2. Open an incident channel named `inc-YYYY-MM-DD-short-name`.
3. Post the severity and a one-line summary.
4. Assign an incident commander. For SEV1, this is always the on-call engineer until someone senior takes over.

## Common failures

### Database connection pool exhausted

Symptom: the API returns error code ERR-5031 and requests wait a long time.
Fix: restart the API pods one at a time, then check for long-running queries. Do not restart all pods at once.

### Queue backlog

Symptom: the dashboard shows more than 10,000 waiting jobs.
Fix: scale the worker deployment to 10 replicas, then look for a failing job that retries forever.

## After the incident

Write a post-incident review within 5 working days. Reviews are blameless: they describe what happened and how to prevent it, not who made a mistake. Share the review in the engineering channel.
