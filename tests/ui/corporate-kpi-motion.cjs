const {test}=require('node:test');
const assert=require('node:assert/strict');
const vm=require('./helpers/localized-vm.cjs');
const fs=require('node:fs');
const context={module:{exports:{}},document:{querySelector:()=>null,addEventListener:()=>{}},window:{matchMedia:()=>({matches:true,addEventListener:()=>{}})}};
vm.runInNewContext(fs.readFileSync('wwwroot/js/appraisals.js','utf8'),context);
const {clamp,offset,ease}=context.module.exports.kpiMotion;
for(const score of [0,60,97.92,100])test(`Score ${score}: correct final arc and count`,()=>{
 const c=2*Math.PI*69;
 assert.ok(Math.abs((c-offset(score))/c-score/100)<1e-12);
 assert.equal((score*ease(1)).toFixed(2),score.toFixed(2));
 assert.equal(ease(0),0);
});
test('Null, invalid and overflow values are visually bounded',()=>{
 assert.equal(clamp(null),0);assert.equal(clamp(NaN),0);
 assert.equal(clamp(-1),0);assert.equal(clamp(120),100);
});
