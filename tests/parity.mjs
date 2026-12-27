import {readFileSync} from 'node:fs';
import assert from 'node:assert/strict';
import {practice,skills} from '../src/Web/src/practice.ts';
const cases=JSON.parse(readFileSync(process.argv[2],'utf8'));
assert.equal(cases.length,120);
for(const {recipe,seed,expected} of cases) assert.deepEqual(practice(recipe,seed),expected);
console.log('Matched 13,440 prompts and answers across 120 generated weeks.');

const example={version:2,grade:2,days:7,difficulty:'Easy',table:7,
  arithmetic:0,mental:0,stories:0,money:0,time:0,fractions:0};
for(const key of skills){
  for(let seed=0;seed<100;seed++){
    const week=practice({...example,[key]:20},seed);
    assert.equal(new Set(week.flat().map(q=>q.prompt)).size,140,key+' seed '+seed);
  }
}
console.log('Checked 600 maximum-size packs for duplicate prompts.');
