// Live image preview for the Add/Edit product form (Views/Products/_ProductForm.cshtml)
(function () {
    const fileInput = document.getElementById('imageFileInput');
    const urlInput = document.getElementById('imageUrlInput');
    const preview = document.getElementById('imgPreview');
    const placeholder = document.getElementById('imgPlaceholder');

    function showPreview(src) {
        if (src) {
            preview.src = src;
            preview.style.display = 'block';
            placeholder.style.display = 'none';
        } else {
            preview.style.display = 'none';
            placeholder.style.display = 'block';
        }
    }

    fileInput.addEventListener('change', () => {
        const file = fileInput.files[0];
        if (file) showPreview(URL.createObjectURL(file));
    });

    urlInput.addEventListener('input', () => {
        if (!fileInput.files.length) showPreview(urlInput.value.trim());
    });
})();
