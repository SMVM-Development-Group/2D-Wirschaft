mergeInto(LibraryManager.library, {
    IOW_SaveSync: function () {
        if (Module.iowSyncStatus === 0) { Module.iowSyncAgain = true; return; }
        Module.iowSyncStatus = 0;
        var flush = function () {
            FS.syncfs(false, function (err) {
                if (err) { Module.iowSyncStatus = -1; console.error('Local save:', err); return; }
                if (Module.iowSyncAgain) { Module.iowSyncAgain = false; flush(); }
                else Module.iowSyncStatus = 1;
            });
        };
        try { flush(); } catch (e) { Module.iowSyncStatus = -1; console.error(e); }
    },
    IOW_SaveSyncStatus: function () { return Module.iowSyncStatus === undefined ? 1 : Module.iowSyncStatus; },
    IOW_SaveExport: function (ptr) {
        var path = UTF8ToString(ptr);
        var bytes = FS.readFile(path);
        var url = URL.createObjectURL(new Blob([bytes], {type:'application/octet-stream'}));
        var a = document.createElement('a'); a.href = url; a.download = 'IslesOfWealth.iow';
        document.body.appendChild(a); a.click(); a.remove();
        setTimeout(function () { URL.revokeObjectURL(url); }, 10000);
    },
    IOW_SaveImport: function (ptr) {
        if (Module.iowImportStatus === 0) return;
        var path = UTF8ToString(ptr); Module.iowImportStatus = 0;
        var input = document.createElement('input'); input.type = 'file'; input.accept = '.iow';
        input.style.display = 'none'; document.body.appendChild(input);
        input.addEventListener('cancel', function () { Module.iowImportStatus = -1; input.remove(); });
        input.addEventListener('change', function () {
            var file = input.files[0]; input.remove();
            if (!file || file.size > 32*1024*1024) { Module.iowImportStatus = -1; return; }
            var reader = new FileReader();
            reader.onload = function () { try { FS.writeFile(path, new Uint8Array(reader.result)); Module.iowImportStatus = 1; } catch (e) { Module.iowImportStatus = -1; } };
            reader.onerror = function () { Module.iowImportStatus = -1; };
            reader.readAsArrayBuffer(file);
        });
        try { input.click(); } catch (e) { Module.iowImportStatus = -1; input.remove(); }
    },
    IOW_SaveImportStatus: function () {
        var status = Module.iowImportStatus;
        if (status === 1 || status === -1) { Module.iowImportStatus = 2; return status; }
        return 0;
    }
});
