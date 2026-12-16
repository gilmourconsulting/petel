// wwwroot/js/layoutHelpers.js
// Layout and scroll management for Blazor

window.LayoutHelpers = {
    _contextStorageKey: 'assist-context-buttons-collapsed',
    _dotNetRef: null,
    _lastHasContext: null,
    _sectionResizeObserver: null,
    _observedSection: null,
    _tableDragReady: false,

    getContextButtonsCollapsed: function() {
        try {
            return sessionStorage.getItem(this._contextStorageKey) === '1';
        } catch (e) {
            return false;
        }
    },

    setContextButtonsCollapsed: function(collapsed) {
        try {
            sessionStorage.setItem(this._contextStorageKey, collapsed ? '1' : '0');
        } catch (e) {
            // Session storage can be blocked; the layout still toggles for this view.
        }
        this.syncContextButtons();
    },

    syncContextButtons: function() {
        const root = document.getElementById('dynamicContent');
        const toggle = document.getElementById('contextButtonsToggle');
        if (!root || !toggle) return;

        const section = root.querySelector('.context-buttons-section');
        const has = !!section;
        if (this._lastHasContext !== has && this._dotNetRef) {
            this._lastHasContext = has;
            this._dotNetRef.invokeMethodAsync('SetHasContextButtons', has).catch(function() {});
        }

        if (this._sectionResizeObserver && this._observedSection !== section) {
            this._sectionResizeObserver.disconnect();
            this._observedSection = section;
            if (section) this._sectionResizeObserver.observe(section);
        }

        if (!section) return;

        const rootRect = root.getBoundingClientRect();
        const secRect = section.getBoundingClientRect();
        const top = (secRect.top - rootRect.top) + 'px';
        const left = (secRect.left - rootRect.left) + 'px';
        if (toggle.style.top !== top) toggle.style.top = top;
        if (toggle.style.left !== left) toggle.style.left = left;
        if (toggle.style.width) toggle.style.width = '';
    },

    initializeTableDragScroll: function() {
        if (this._tableDragReady) return;
        this._tableDragReady = true;

        const interactive = 'button, a, input, select, textarea, label, summary, [role="button"], .dock-resize-handle';

        const verticalScroller = (container) => {
            if (container.scrollHeight > container.clientHeight + 1) return container;
            let node = container.parentElement;
            while (node && node !== document.body) {
                const overflowY = getComputedStyle(node).overflowY;
                if ((overflowY === 'auto' || overflowY === 'scroll' || overflowY === 'overlay')
                    && node.scrollHeight > node.clientHeight + 1) {
                    return node;
                }
                node = node.parentElement;
            }
            return document.getElementById('mainContentScroller');
        };

        document.addEventListener('pointerdown', (e) => {
            if (e.button !== 0 || e.pointerType !== 'mouse') return;
            const container = e.target.closest?.('.table-container');
            if (!container || e.target.closest?.(interactive)) return;
            if (e.target === container) return;

            const startX = e.clientX;
            const startY = e.clientY;
            let lastX = startX;
            let lastY = startY;
            let dragging = false;
            const yScroller = verticalScroller(container);

            const onMove = (ev) => {
                const dx = ev.clientX - lastX;
                const dy = ev.clientY - lastY;
                lastX = ev.clientX;
                lastY = ev.clientY;

                if (!dragging) {
                    if (Math.hypot(ev.clientX - startX, ev.clientY - startY) < 5) return;
                    dragging = true;
                    container.classList.add('is-dragging');
                    document.body.classList.add('table-drag-scrolling');
                }

                ev.preventDefault();
                if (yScroller === container) {
                    container.scrollBy({ left: -dx, top: -dy });
                } else {
                    container.scrollBy({ left: -dx, top: 0 });
                    if (yScroller) yScroller.scrollBy({ left: 0, top: -dy });
                }
            };

            const onUp = () => {
                window.removeEventListener('pointermove', onMove);
                window.removeEventListener('pointerup', onUp);
                window.removeEventListener('pointercancel', onUp);
                container.classList.remove('is-dragging');
                document.body.classList.remove('table-drag-scrolling');
                if (!dragging) return;

                const stopClick = (ev) => {
                    ev.preventDefault();
                    ev.stopPropagation();
                    window.removeEventListener('click', stopClick, true);
                };
                window.addEventListener('click', stopClick, true);
            };

            window.addEventListener('pointermove', onMove);
            window.addEventListener('pointerup', onUp);
            window.addEventListener('pointercancel', onUp);
        });
    },

    initializeScrollObserver: function(dotNetRef) {
        this._dotNetRef = dotNetRef || null;
        const mainContent = document.getElementById('mainContentScroller');
        if (!mainContent) {
            this.initializeTableDragScroll();
            return;
        }

        let resizeTimeout;
        const cardHeights = new Map(); // Store heights for each card
        
        // Measure actual footer dimensions
        const footer = document.querySelector('.system-footer');
        const footerHeight = footer ? footer.offsetHeight : 50;
        
        console.log('📐 Footer height:', footerHeight + 'px');
        
        const adjustContentCardHeight = (detailCard, isExpanding) => {
            // Find the parent content-card
            const contentCard = detailCard.closest('.content-card');
            if (!contentCard) return;

            // Get the detail card content
            const cardContent = detailCard.querySelector('.detail-card-content');
            if (!cardContent) return;

            const cardId = detailCard.id || detailCard.getAttribute('data-card-id') || 
                          Array.from(contentCard.querySelectorAll('.detail-card')).indexOf(detailCard);

            if (isExpanding) {
                // Store the collapsed height before expansion
                const collapsedHeight = 36; // Assume default collapsed height
                cardHeights.set(cardId, collapsedHeight);
                
                // Wait for expansion animation to complete
                setTimeout(() => {
                    const expandedHeight = detailCard.offsetHeight;
                    const heightDiff = expandedHeight - collapsedHeight;
                    
                    console.log('📏 Card expansion:', {
                        cardId: cardId,
                        collapsedHeight: collapsedHeight + 'px',
                        expandedHeight: expandedHeight + 'px',
                        difference: heightDiff + 'px'
                    });
                    
                    if (heightDiff > 0) {
                        // Grow the content-card by the difference
                        const currentHeight = contentCard.clientHeight;
                        const newHeight = currentHeight + heightDiff;
                        contentCard.style.height = newHeight + 'px';
                        contentCard.style.minHeight = newHeight + 'px';
                        
                        console.log('✅ Content card grown to:', newHeight + 'px');
                    }
                }, 350); // Match CSS transition time
            } else {
                // Collapsing - shrink back to stored height
                const expandedHeight = detailCard.offsetHeight;
                
                setTimeout(() => {
                    const collapsedHeight = cardHeights.get(cardId) || detailCard.offsetHeight;
                    const heightDiff = expandedHeight - collapsedHeight;
                    
                    console.log('📏 Card collapse:', {
                        cardId: cardId,
                        expandedHeight: expandedHeight + 'px',
                        collapsedHeight: collapsedHeight + 'px',
                        difference: heightDiff + 'px'
                    });
                    
                    if (heightDiff > 0) {
                        // Shrink the content-card by the difference
                        const currentHeight = contentCard.offsetHeight;
                        const newHeight = Math.max(currentHeight - heightDiff, 0);
                        
                        if (newHeight > 0) {
                            contentCard.style.height = newHeight + 'px';
                            contentCard.style.minHeight = newHeight + 'px';
                            
                            console.log('✅ Content card shrunk to:', newHeight + 'px');
                        } else {
                            // Reset to auto if calculation results in 0
                            contentCard.style.height = 'auto';
                            contentCard.style.minHeight = '0';
                        }
                    }
                    
                    cardHeights.delete(cardId);
                }, 350);
            }
        };

        if (!this._sectionResizeObserver && typeof ResizeObserver !== 'undefined') {
            this._sectionResizeObserver = new ResizeObserver(() => {
                window.LayoutHelpers.syncContextButtons();
            });
        }

        // Watch for DOM mutations (cards expanding/collapsing, content loading)
        const observer = new MutationObserver((mutations) => {
            window.LayoutHelpers.syncContextButtons();
            mutations.forEach(mutation => {
                // Check for class changes on detail-card (collapsed <-> expanded)
                if (mutation.type === 'attributes' && mutation.attributeName === 'class') {
                    const target = mutation.target;
                    if (target.classList && target.classList.contains('detail-card')) {
                        const isExpanded = target.classList.contains('expanded');
                        const wasExpanded = mutation.oldValue && mutation.oldValue.includes('expanded');
                        
                        // Detect expansion or collapse
                        if (isExpanded && !wasExpanded) {
                            console.log('🔽 Card expanding...');
                            adjustContentCardHeight(target, true);
                        } else if (!isExpanded && wasExpanded) {
                            console.log('🔼 Card collapsing...');
                            adjustContentCardHeight(target, false);
                        }
                    }
                }
            });
        });

        // Observe the dynamic content container
        const dynamicContent = document.getElementById('dynamicContent');
        if (dynamicContent) {
            observer.observe(dynamicContent, {
                childList: true,
                subtree: true,
                attributes: true,
                attributeFilter: ['class'],
                attributeOldValue: true
            });

            console.log('✅ Scroll recalculation observer initialized');
        }

        // Handle window resize with debouncing
        window.addEventListener('resize', () => {
            clearTimeout(resizeTimeout);
            resizeTimeout = setTimeout(() => {
                window.LayoutHelpers.syncContextButtons();
            }, 250);
        });

        window.LayoutHelpers.syncContextButtons();
        this.initializeTableDragScroll();
        console.log('✅ Layout helpers initialized');
    },

    capturePointer: function(el, pointerId) {
        if (el && typeof el.setPointerCapture === "function")
            el.setPointerCapture(pointerId);
    },

    getClientHeight: function(selector) {
        const el = document.querySelector(selector);
        return el ? el.clientHeight : (window.innerHeight || 0);
    }
};
