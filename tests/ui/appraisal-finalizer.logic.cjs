const {test}=require('node:test');const assert=require('node:assert/strict');const fs=require('node:fs');const vm=require('./helpers/localized-vm.cjs');
const source=fs.readFileSync(require('node:path').join(__dirname,'../../wwwroot/js/appraisals.js'),'utf8');
test('HR choices exclude the employee, reviewer and every selected bulk participant',()=>{
 let changed;let selected=[{value:'1'},{value:'2'}];
 const hr={value:'2',options:[]};hr.options=['','1','2','3'].map(value=>({value,disabled:false,get selected(){return hr.value===value;}}));
 const form={querySelector:()=>hr,querySelectorAll:()=>selected,addEventListener(n,fn){if(n==='change')changed=fn;}};
 const page={classList:{contains:()=>false},dataset:{},querySelector:()=>null,querySelectorAll:s=>s==='form'?[form]:[],addEventListener(){}};
 vm.runInNewContext(source,{document:{querySelector:s=>s==='.kpi-appraisal-page'?page:null,addEventListener(){},documentElement:{dataset:{}}},window:{addEventListener(){},matchMedia:()=>({matches:false,addEventListener(){}})},HTMLFormElement:class{}});
 assert.equal(hr.value,'');assert.equal(hr.options[1].disabled,true);assert.equal(hr.options[2].disabled,true);assert.equal(hr.options[3].disabled,false);
 hr.value='3';selected=[{value:'1'},{value:'2'},{value:'3'}];changed();assert.equal(hr.options[3].disabled,true);assert.equal(hr.value,'');
 selected=[{value:'1'}];changed();assert.equal(hr.options[2].disabled,false);assert.equal(hr.options[3].disabled,false);assert.equal(hr.options.length,4);
});
