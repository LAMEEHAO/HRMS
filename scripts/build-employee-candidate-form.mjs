import fs from 'node:fs/promises';
import {fileURLToPath} from 'node:url';
import {tmpdir} from 'node:os';
import path from 'node:path';
import {Workbook,SpreadsheetFile} from '@oai/artifact-tool';
const output=process.argv[2]??fileURLToPath(new URL('../Data/Templates/EmployeeCandidateForm.xlsx',import.meta.url));
const previewDir=process.argv[3]??path.join(tmpdir(),'hrms-candidate-form-preview');
const w=Workbook.create(), s=w.worksheets.add('Employee Form');
s.showGridLines=false;s.tabColor='#4652DE';
s.getRange('A1:H45').format.font={name:'Aptos',size:11,color:'#26364D'};
s.getRange('A1:H45').format.fill='#FFFFFF';s.getRange('A1:H45').format.rowHeight=28;s.getRange('A1:H45').format.verticalAlignment='center';
s.getRange('A1:H45').format.columnWidth=12;s.getRange('A:A').format.columnWidth=3;s.getRange('H:H').format.columnWidth=15;
function merge(range,text,{fill='#FFFFFF',size=11,bold=false,color='#26364D',height=28,align='left'}={}){
 const r=s.getRange(range);if(range.split(':')[0]!==range.split(':')[1])r.merge();r.values=[[text]];r.format.fill=fill;r.format.font={name:'Aptos',size,bold,color};r.format.wrapText=true;r.format.verticalAlignment='center';r.format.horizontalAlignment=align;r.format.rowHeight=height;return r;
}
merge('B1:H1','',{fill:'#4652DE',height:6});
merge('B2:C4','HR',{size:28,bold:true,color:'#4652DE',align:'center'});
merge('D2:H2','HQ HRMS',{size:13,bold:true,color:'#4B5C73',height:28});
merge('D3:H3','Employee information form',{size:21,bold:true,color:'#1C2A40',height:34});
merge('D4:H4','Complete and return to your HR team',{size:10,color:'#66758A',height:22});
s.getRange('B2:H4').format.borders={preset:'outside',style:'thin',color:'#DCE3EF'};
merge('B5:H5','Complete the blue fields below. Use the dropdown lists where available.',{fill:'#F1F4FC',size:10,color:'#405476',height:30});
merge('B6:H6','* Required   Dates: YYYY-MM-DD   Keep identity, phone and account numbers as text.',{fill:'#F1F4FC',size:10,color:'#405476',height:22});
function section(row,number,title){s.getRange(`B${row}`).setNumberFormat('00');merge(`B${row}:B${row}`,number,{fill:'#4652DE',size:11,bold:true,color:'#FFFFFF',height:28,align:'center'});merge(`C${row}:H${row}`,title,{fill:'#EAEFFC',size:12,bold:true,color:'#293F68',height:28});}
function note(row,text,height=22){merge(`B${row}:H${row}`,text,{size:10,color:'#6A788B',height});}
section(7,'01','Personal information');section(18,'02','Contact information');note(19,'Include your country code in phone numbers.');
section(26,'03','Bank information');note(27,'Supply your own bank account details for HR to verify.');
section(32,'04','Statutory information');note(33,'Complete the numbers that apply to you. Leave unknown optional fields blank.');
const fields=[[0,8,'Full name *'],[1,9,'Preferred name'],[11,10,'Identity / passport number *'],[12,11,'Date of birth *'],[18,12,'Gender'],[19,13,'Nationality'],[20,14,'Race'],[21,15,'Religion'],[22,16,'Marital status'],[13,20,'Mobile number *'],[14,21,'Personal email'],[17,22,'Home phone'],[15,23,'Current address'],[16,24,'Permanent address'],[28,28,'Bank'],[29,29,'Account holder name'],[30,30,'Account number'],[23,34,'EPF number'],[24,35,'SOCSO number'],[25,36,'EIS number'],[26,37,'Income tax number'],[27,38,'Tax residency']];
for(const [field,row,label] of fields){
 const height=row===23||row===24?50:28;
 const l=merge(`B${row}:D${row}`,label,{size:11,bold:label.endsWith('*'),color:label.endsWith('*')?'#253D69':'#45556D',height});
 l.format.borders={bottom:{style:'thin',color:'#EDF0F6'}};
 const v=merge(`E${row}:H${row}`,'',{fill:row%2===0?'#F2F5FF':'#F7F9FF',height});v.setNumberFormat('@');
 v.format.borders={preset:'outside',style:'thin',color:'#DCE4F3'};
}
for(const row of [17,25,31])s.getRange(`B${row}:H${row}`).format.rowHeight=12;
merge('B39:H39','Before you return your form',{fill:'#EAEFFC',bold:true,size:11,color:'#293F68',height:28});
note(40,'1. Review your required fields, contact details and bank account number.',28);
note(41,'2. Save this workbook as .xlsx and return it to your HR team.',28);
merge('B42:H42','HR completes employment, salary and login details. Emergency contacts, dependants and supporting documents are collected separately.',{fill:'#F6F8FC',size:10,color:'#65758C',height:40});
merge('B43:H43','HRMS Candidate Form v1. Keep the worksheet name, labels and field locations unchanged.',{size:8,color:'#8390A3',height:22});
s.getRange('B43:H43').format.borders={top:{style:'thin',color:'#DCE3EF'}};
s.getRange('B44:H45').format.rowHeight=10;
const ref=w.worksheets.add('Reference');ref.getRange('A1').values=[['Available choices are supplied by HRMS when downloaded.']];ref.getRange('A1').format.columnWidth=70;
w.recalculate();await fs.mkdir(previewDir,{recursive:true});await (await SpreadsheetFile.exportXlsx(w)).save(output);
for(const [a,b] of [[1,24],[26,43]]){const p=await w.render({sheetName:'Employee Form',range:`A${a}:H${b}`,scale:1});await fs.writeFile(`${previewDir}/form-${a}.png`,new Uint8Array(await p.arrayBuffer()));}
console.log((await w.inspect({kind:'match',searchTerm:'#REF!|#VALUE!',options:{useRegex:true,maxResults:10},summary:'Final error check'})).ndjson);
