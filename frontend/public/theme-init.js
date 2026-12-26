(function () {
      var theme;
      try { theme = localStorage.getItem('attendance.theme'); } catch (error) { /* storage can be unavailable */ }
      if (theme !== 'light' && theme !== 'dark') {
        theme = window.matchMedia && window.matchMedia('(prefers-color-scheme: dark)').matches ? 'dark' : 'light';
      }
      document.documentElement.dataset.theme = theme;
      var meta = document.querySelector('meta[name="theme-color"]');
      if (meta) meta.content = theme === 'dark' ? '#101010' : '#F4F4F5';
    })();
