// Saves text as a downloaded file. Called from JsTextFileSaver through IJSRuntime.
window.penguinPlankFiles = {
    saveText: function (fileName, text, contentType) {
        const blob = new Blob([text], { type: contentType });
        const url = URL.createObjectURL(blob);
        const link = document.createElement('a');
        link.href = url;
        link.download = fileName;
        link.style.display = 'none';
        document.body.appendChild(link);
        link.click();
        document.body.removeChild(link);
        // Revoke after the click has been handled so the download is not cancelled.
        setTimeout(function () { URL.revokeObjectURL(url); }, 0);
    }
};
