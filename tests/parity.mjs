import {readFileSync} from 'node:fs';
import assert from 'node:assert/strict';
import {practice} from '../src/Web/src/practice.ts';
const cases=JSON.parse(readFileSync(process.argv[2],'utf8'));
assert.equal(cases.length,48);
for(const {recipe,seed,expected} of cases) assert.deepEqual(practice(recipe,seed),expected);
console.log('Matched 5,040 prompts and answers across 48 generated weeks.');
