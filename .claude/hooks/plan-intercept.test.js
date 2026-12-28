const test = require('node:test');
const assert = require('node:assert/strict');
const { matchesPlanRequest } = require('./plan-intercept.js');

test('asks to make or write a plan match', () => {
  assert.equal(matchesPlanRequest('make a plan for the repo management feature'), true);
  assert.equal(matchesPlanRequest('write a plan to add tray settings'), true);
  assert.equal(matchesPlanRequest('can you plan this out?'), true);
  assert.equal(matchesPlanRequest('draft the plan for unit 3'), true);
});

test('mentions of the plans folder match', () => {
  assert.equal(matchesPlanRequest('save it under docs/plans'), true);
});

test('unrelated prompts do not match', () => {
  assert.equal(matchesPlanRequest('fix the failing test in IndexerClient'), false);
  assert.equal(matchesPlanRequest('what is the plan for the weekend'), false);
  assert.equal(matchesPlanRequest('explain the planning category'), false);
});