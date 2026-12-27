mergeInto(LibraryManager.library, {
    VoyageOpenGameWindow: function () {
        var gameWindow = window.open("about:blank", "_blank", "popup,width=1100,height=800");
        if (!gameWindow) return 0;

        gameWindow.opener = null;
        gameWindow.location.replace(window.location.href);
        return 1;
    },

    VoyageCopyRoomCode: function (codePointer) {
        var code = UTF8ToString(codePointer);
        var showCode = function () { window.prompt("Beitrittscode kopieren", code); };
        if (navigator.clipboard) {
            navigator.clipboard.writeText(code).catch(showCode);
        } else {
            showCode();
        }
    }
});
