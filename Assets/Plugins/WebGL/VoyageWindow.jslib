mergeInto(LibraryManager.library, {
    VoyageInitTouch: function () {
        var canvas = Module['canvas'];
        var mobile = navigator.maxTouchPoints > 0 && window.matchMedia('(pointer: coarse)').matches;
        if (canvas) {
            // Leave page scrolling and text entry outside the game untouched.
            canvas.style.touchAction = 'none';
            canvas.style.overscrollBehavior = 'contain';
            canvas.style.webkitTouchCallout = 'none';
            canvas.style.webkitUserSelect = 'none';
            canvas.style.userSelect = 'none';
            if (mobile) canvas.addEventListener('contextmenu', function (event) {
                event.preventDefault();
            });
        }
        return mobile ? 1 : 0;
    },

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
