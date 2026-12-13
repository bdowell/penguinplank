// Browser file and clipboard helpers. Called from JsTextFileSaver and JsSocialDeviceTools through IJSRuntime.
window.penguinPlankFiles = {
    saveText: function (fileName, text, contentType) {
        const blob = new Blob([text], { type: contentType });
        window.penguinPlankFiles.downloadBlob(fileName, blob);
    },

    // Saves bytes as a downloaded file. The bytes arrive as a Uint8Array from Blazor, or as a base64 string.
    saveBytes: function (fileName, bytes, contentType) {
        let data = bytes;
        if (typeof bytes === 'string') {
            const binary = atob(bytes);
            data = new Uint8Array(binary.length);
            for (let i = 0; i < binary.length; i++) {
                data[i] = binary.charCodeAt(i);
            }
        }

        const blob = new Blob([data], { type: contentType });
        window.penguinPlankFiles.downloadBlob(fileName, blob);
    },

    // Copies text to the clipboard. Returns true when copied and false when the clipboard is unavailable.
    copyText: async function (text) {
        try {
            if (navigator.clipboard && navigator.clipboard.writeText) {
                await navigator.clipboard.writeText(text);
                return true;
            }
        } catch (error) {
            // Fall through to the textarea fallback.
        }

        let area = null;
        try {
            area = document.createElement('textarea');
            area.value = text;
            area.setAttribute('readonly', '');
            area.style.position = 'fixed';
            area.style.top = '0';
            area.style.left = '-9999px';
            area.style.opacity = '0';
            document.body.appendChild(area);
            area.select();
            area.setSelectionRange(0, text.length);
            return document.execCommand('copy') === true;
        } catch (error) {
            return false;
        } finally {
            if (area !== null && area.parentNode) {
                area.parentNode.removeChild(area);
            }
        }
    },

    downloadBlob: function (fileName, blob) {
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
