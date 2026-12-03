mergeInto(LibraryManager.library, {
  $ThrowACardBestScoreCookie: {
    key: "ThrowACard.BestScore",
    read: function () {
      try {
        var prefix = this.key + "=";
        var entries = document.cookie.split(";");
        for (var i = 0; i < entries.length; i++) {
          var entry = entries[i].trim();
          if (entry.indexOf(prefix) !== 0) continue;
          var value = entry.substring(prefix.length);
          if (/^[0-9]{1,10}$/.test(value) && Number(value) <= 2147483647)
            return Number(value);
        }
      } catch (error) {
        return 0;
      }
      return 0;
    }
  },

  ThrowACard_LoadBestScore__deps: ["$ThrowACardBestScoreCookie"],
  ThrowACard_LoadBestScore: function () {
    return ThrowACardBestScoreCookie.read();
  },

  ThrowACard_StoreBestScore__deps: ["$ThrowACardBestScoreCookie"],
  ThrowACard_StoreBestScore: function (score) {
    var stored = ThrowACardBestScoreCookie.read();
    if (stored >= score) return stored;
    try {
      var secure = window.location.protocol === "https:" ? "; Secure" : "";
      document.cookie = ThrowACardBestScoreCookie.key + "=" + score +
        "; Max-Age=31536000; Path=/; SameSite=Lax" + secure;
    } catch (error) {
      return score;
    }
    return score;
  }
});
