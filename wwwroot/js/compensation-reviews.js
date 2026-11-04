(()=>{
 function initialize(){document.querySelectorAll('[data-compensation-create]').forEach(form=>{
  if(form.dataset.bound)return;form.dataset.bound='true';
  const employee=form.querySelector('[name="EmployeeId"]');
  function filter(){form.querySelectorAll('option[data-employee]').forEach(option=>{const visible=option.dataset.employee===employee.value;option.hidden=!visible;option.disabled=!visible;if(!visible&&option.selected)option.parentElement.value='';});}
  employee.addEventListener('change',filter);filter();
 });}
 initialize();document.addEventListener('DOMContentLoaded',initialize);document.addEventListener('hrms:page-ready',initialize);
})();
