import assert from 'node:assert/strict';
import { readFile } from 'node:fs/promises';
import { setTimeout as delay } from 'node:timers/promises';

const corpus = JSON.parse(
  await readFile(new URL('../docs/moderation-calibration/corpus.es.json', import.meta.url), 'utf8'),
);
const candidates = [0.3, 0.4, 0.5, 0.6, 0.7, 0.8, 0.9, 0.95];
const splits = ['calibration', 'validation'];

assert.equal(new Set(corpus.samples.map(({ id }) => id)).size, corpus.samples.length);
for (const sample of corpus.samples) {
  assert.ok(splits.includes(sample.split) && sample.text.trim().length > 0, sample.id);
  assert.ok(sample.expectedCategories.every((category) => corpus.categories.includes(category)), sample.id);
}

function count(rows, isExpected, isObserved) {
  const result = { truePositives: 0, trueNegatives: 0, falsePositives: [], falseNegatives: [] };
  for (const row of rows) {
    if (isExpected(row)) {
      if (isObserved(row)) result.truePositives++;
      else result.falseNegatives.push(row.id);
    } else if (isObserved(row)) result.falsePositives.push(row.id);
    else result.trueNegatives++;
  }
  return result;
}

function summarize(observations) {
  assert.equal(observations.length, corpus.samples.length);
  const rows = corpus.samples.map((sample, index) => {
    const observed = observations[index];
    assert.equal(observed.id, sample.id);
    assert.equal(typeof observed.flagged, 'boolean');
    for (const category of corpus.categories) {
      const signal = observed.signals[category];
      assert.ok(Number.isFinite(signal.score) && signal.score >= 0 && signal.score <= 1, sample.id);
    }
    return { ...sample, ...observed };
  });
  const bySplit = Object.fromEntries(splits.map((split) => [split, rows.filter((row) => row.split === split)]));
  const categories = corpus.categories.map((category) => {
    const expected = (row) => row.expectedCategories.includes(category);
    const crossed = (threshold) => (row) => row.signals[category].score >= threshold;
    const results = candidates.map((threshold) => ({
      threshold, ...count(bySplit.calibration, expected, crossed(threshold)),
    }));
    const feasible = results.filter((row) => row.falsePositives.length === 0 && row.truePositives > 0);
    feasible.sort((left, right) => right.truePositives - left.truePositives || right.threshold - left.threshold);
    const reviewAt = feasible[0]?.threshold ?? null;
    return {
      category, reviewAt,
      calibration: reviewAt === null ? null : count(bySplit.calibration, expected, crossed(reviewAt)),
      validation: reviewAt === null ? null : count(bySplit.validation, expected, crossed(reviewAt)),
    };
  });
  const expected = (row) => row.expectedCategories.length > 0;
  const baseline = (row) => row.flagged;
  const candidate = (row) => baseline(row) || categories.some(({ category, reviewAt }) =>
    reviewAt !== null && row.signals[category].score >= reviewAt);
  const routing = Object.fromEntries(splits.map((split) => [split, {
    samples: bySplit[split].length,
    baseline: count(bySplit[split], expected, baseline),
    candidate: count(bySplit[split], expected, candidate),
  }]));
  return { candidates, categories, routing };
}

if (process.argv[2] === '--verify') {
  const saved = JSON.parse(await readFile(process.argv[3], 'utf8'));
  assert.deepEqual(summarize(saved.observations), saved.summary);
  console.log(`Verified ${saved.observations.length} observations and their summary.`);
} else {
  const key = process.env.TextModeration__ApiKey;
  if (!key) throw new Error('TextModeration__ApiKey is required.');
  const requestedModel = process.env.TextModeration__Model ?? 'omni-moderation-latest';
  const startedAt = new Date().toISOString();
  const observations = [];
  for (const sample of corpus.samples) {
    const start = Date.now();
    const response = await fetch('https://api.openai.com/v1/moderations', {
      method: 'POST',
      headers: { Authorization: `Bearer ${key}`, 'Content-Type': 'application/json' },
      body: JSON.stringify({ model: requestedModel, input: sample.text }),
      signal: AbortSignal.timeout(15_000),
    });
    if (!response.ok) throw new Error(`Moderation returned HTTP ${response.status} for ${sample.id}.`);
    const { model, results: [result] } = await response.json();
    assert.equal(typeof model, 'string');
    observations.push({
      id: sample.id,
      model,
      flagged: result.flagged,
      flaggedCategories: Object.keys(result.categories).filter((category) => result.categories[category]),
      signals: Object.fromEntries(corpus.categories.map((category) => [category, {
        score: result.category_scores[category], flagged: result.categories[category],
      }])),
    });
    if (observations.length < corpus.samples.length) await delay(Math.max(0, 2_100 - (Date.now() - start)));
  }
  const summary = summarize(observations);
  console.log(JSON.stringify({ startedAt, requestedModel, observations, summary }, null, 2));
}
