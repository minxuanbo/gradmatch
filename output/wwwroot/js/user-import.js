const file = document.getElementById("file");
const error = document.getElementById("file-error");
function checkFile() {
    const selected = file.files[0];
    const message = !selected ? "请选择已填写的模板。" :
        !selected.name.toLowerCase().endsWith(".xlsx") ? "请上传 .xlsx 格式的文件。" :
        !selected.size || selected.size > 1024 * 1024 ? "文件为空或超过 1 MB，请重新选择。" : "";
    error.textContent = message;
    file.setCustomValidity(message);
    file.setAttribute("aria-invalid", String(!!message));
}
file.addEventListener("change", checkFile);
file.addEventListener("invalid", checkFile);
