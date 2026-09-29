// The One Translator — Interactive Landing Page Logic (v5.0)

document.addEventListener('DOMContentLoaded', () => {
  // 1. Mobile Menu Toggle
  const mobileToggle = document.getElementById('mobileToggle');
  const navLinks = document.getElementById('navLinks');

  if (mobileToggle && navLinks) {
    mobileToggle.addEventListener('click', () => {
      navLinks.classList.toggle('open');
      mobileToggle.classList.toggle('active');
    });

    // Close menu when clicking link
    navLinks.querySelectorAll('.nav-link').forEach(link => {
      link.addEventListener('click', () => {
        navLinks.classList.remove('open');
        mobileToggle.classList.remove('active');
      });
    });
  }

  // 2. Manga Studio Showcase Tab Switcher
  const tabBtns = document.querySelectorAll('.comparison-tabs .tab-btn');
  const viewItems = {
    cleaned: document.getElementById('viewCleaned'),
    raw: document.getElementById('viewRaw'),
    studio: document.getElementById('viewStudio')
  };

  tabBtns.forEach(btn => {
    btn.addEventListener('click', () => {
      const targetView = btn.getAttribute('data-view');
      
      // Update buttons
      tabBtns.forEach(b => b.classList.remove('active'));
      btn.classList.add('active');

      // Update view items
      Object.keys(viewItems).forEach(key => {
        if (viewItems[key]) {
          viewItems[key].classList.toggle('active', key === targetView);
        }
      });
    });
  });

  // 3. Documentation Category Tabs
  const docNavBtns = document.querySelectorAll('.doc-nav-btn');
  const docPanels = document.querySelectorAll('.doc-panel');

  docNavBtns.forEach(btn => {
    btn.addEventListener('click', () => {
      const targetId = btn.getAttribute('data-target');

      docNavBtns.forEach(b => b.classList.remove('active'));
      btn.classList.add('active');

      docPanels.forEach(panel => {
        panel.classList.toggle('active', panel.id === targetId);
      });
    });
  });

  // 4. Hotkeys Copy Button
  const copyButtons = document.querySelectorAll('.copy-key-btn');
  copyButtons.forEach(btn => {
    btn.addEventListener('click', () => {
      const textToCopy = btn.getAttribute('data-copy');
      if (textToCopy) {
        navigator.clipboard.writeText(textToCopy).then(() => {
          const originalText = btn.textContent;
          btn.textContent = 'Copied!';
          btn.style.background = 'var(--accent-emerald)';
          btn.style.color = '#fff';

          setTimeout(() => {
            btn.textContent = originalText;
            btn.style.background = '';
            btn.style.color = '';
          }, 1800);
        });
      }
    });
  });

  // 5. FAQ Accordion Toggle
  const faqItems = document.querySelectorAll('.faq-item');
  faqItems.forEach(item => {
    const question = item.querySelector('.faq-question');
    if (question) {
      question.addEventListener('click', () => {
        const isOpen = item.classList.contains('open');
        // Close others
        faqItems.forEach(i => i.classList.remove('open'));
        if (!isOpen) {
          item.classList.add('open');
        }
      });
    }
  });

  // 6. Smooth Navbar background on scroll
  const navbar = document.getElementById('navbar');
  window.addEventListener('scroll', () => {
    if (window.scrollY > 30) {
      navbar.style.borderBottomColor = 'rgba(139, 92, 246, 0.25)';
      navbar.style.background = 'rgba(7, 9, 14, 0.9)';
    } else {
      navbar.style.borderBottomColor = 'var(--border-subtle)';
      navbar.style.background = 'var(--bg-surface-glass)';
    }
  });
});
