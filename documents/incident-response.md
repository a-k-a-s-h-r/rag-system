# Incident Response Runbook

This runbook is for the on-call engineer when a production service is failing. It tells you what to do in the first minutes, how to talk to others, and how to learn from the incident afterwards. Stay calm and follow the steps in order.

## Severity levels

- **SEV1:** The service is down for most customers, or data is being lost. Respond within 5 minutes.
- **SEV2:** A major feature is broken, but the service is up. Respond within 30 minutes.
- **SEV3:** A minor problem with a workaround. Handle it during working hours.

If you are not sure which level applies, choose the higher one. It is easy to lower the severity later, but a slow response to a real SEV1 is costly.

## First 15 minutes

1. Acknowledge the page in the on-call tool.
2. Open an incident channel named `inc-YYYY-MM-DD-short-name`.
3. Post the severity and a one-line summary.
4. Assign an incident commander. For SEV1, this is always the on-call engineer until someone senior takes over.

The incident commander does not fix the problem. Their job is to keep the timeline, decide who works on what, and make sure that customers are informed. If you are the only person available, you are both commander and fixer, so write short notes in the channel as you go. Those notes become the timeline in the review.

## Communication

Post an update in the incident channel every 15 minutes for SEV1 and every 60 minutes for SEV2, even when there is nothing new. Silence makes people worry and leads to many questions.

For SEV1 incidents, the support team posts a message on the public status page within 20 minutes. The message says what customers see, not what the cause is. Do not guess about the cause in public. When the problem is fixed, post a final message that says the service is back to normal.

Never share customer data, secrets or API keys in the incident channel, because many people can read it.

## Common failures

### Database connection pool exhausted

Symptom: the API returns error code ERR-5031 and requests wait a long time.
Fix: restart the API pods one at a time, then check for long-running queries. Do not restart all pods at once, because that drops every open request and makes the problem worse.

If the pool fills up again within an hour, a slow query is the likely cause. Look at the slow query log and ask the owning team to fix the query or add an index.

### Queue backlog

Symptom: the dashboard shows more than 10,000 waiting jobs.
Fix: scale the worker deployment to 10 replicas, then look for a failing job that retries forever. A single bad job can block a worker and starve the rest of the queue.

### Bad release

Symptom: errors start right after a deployment.
Fix: roll back first, and investigate second. Use the rollback command below. Rolling back is always allowed for the on-call engineer and needs no approval.

```bash
# Roll back the api deployment to the previous release
kubectl rollout undo deployment/api --namespace production
```

After a rollback, check that the error rate drops within 5 minutes. If it does not, the release was not the cause, so start looking elsewhere.

## On-call handover

The on-call rotation changes every Monday at 10:00. The engineer who is going off duty must hand over in a short call, and both engineers must join. A handover by chat message alone is not accepted, because small details get lost in writing.

During the call, the outgoing engineer goes through every open incident, even the ones that look finished. For each one they say what the current state is, what has already been tried, and what they would try next. They also name any customer who is waiting for an answer, because an unanswered customer is the most common thing that is forgotten at a handover.

The outgoing engineer then walks through the alerts that fired during the week. Alerts that fired many times without any action are a sign that the alert is too noisy. Write these down in the handover note, and the team lead will decide in the weekly meeting whether to change the alert or to remove it. Never silence an alert on your own without writing the reason in the note.

The incoming engineer checks three things before the call ends. First, that their phone receives a test page from the on-call tool, because a page that never arrives is the same as no on-call. Second, that they can log in to the production dashboard and to the cluster with their own account. Third, that they know who is the backup engineer for the week and how to reach them.

If the incoming engineer cannot be on call, for example because of illness, they must tell the team lead at least 24 hours before the rotation changes, so that the lead can find a replacement. Swapping shifts between two engineers is allowed, but both of them must write the swap in the on-call tool, otherwise the pages still go to the wrong person.

The handover note is saved in the team wiki under "On-call". Keep each note short and use the same headings every week: open incidents, noisy alerts, planned changes and anything unusual. Notes older than 12 weeks may be archived.

## After the incident

Write a post-incident review within 5 working days. Reviews are blameless: they describe what happened and how to prevent it, not who made a mistake. Share the review in the engineering channel. Each review must list at least one follow-up task with an owner and a due date, and the team lead checks every month that these tasks are done.
