const {test}=require('node:test'),assert=require('node:assert/strict');
const {rangeAt}=require('../../wwwroot/js/appraisal-timeline.js');
for(const x of [0,.25,.5,1])for(const next of [7,30,90,365])test(`Zoom ${next} anchored at ${x}`,()=>{const before=100+x*200,r=rangeAt(100,200,next,x);assert.equal(r.start+x*r.span,before);});
