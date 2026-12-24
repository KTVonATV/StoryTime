/**
 * Umami data-before-send hook. Named globally — Umami only invokes the global named in data-before-send (not a property on the tracker object).
 * Return false to drop the event; otherwise return the payload unchanged.
 */
function storytimeUmamiBeforeSend(type, payload) {
    try {
        var pathFromPayload = "";
        var raw = payload && payload.url ? String(payload.url) : "";
        if (raw) {
            if (raw.charAt(0) === "/") {
                pathFromPayload = raw.split(/[?#]/)[0];
            } else {
                pathFromPayload = new URL(raw, location.origin).pathname;
            }
        }
        var pathFromLocation = "";
        if (typeof location !== "undefined" && location.pathname) {
            pathFromLocation = String(location.pathname).split(/[?#]/)[0];
        }
        if (storytimeUmamiIsAdminPath(pathFromPayload) || storytimeUmamiIsAdminPath(pathFromLocation)) {
            return false;
        }
    } catch (e) { }
    return payload;
}

function storytimeUmamiIsAdminPath(path) {
    if (!path) return false;
    // ASP.NET routes /Admin to the same page — compare case-insensitively.
    // Still does not match /adminfoo or /administrator.
    var p = String(path).toLowerCase();
    return p === "/admin" || p.indexOf("/admin/") === 0;
}
