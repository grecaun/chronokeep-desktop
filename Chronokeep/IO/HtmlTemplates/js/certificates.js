/*
 * Chronokeep Desktop - Race Scoring Software
 * Copyright (C) 2026 James Sentinella
 *
 * This program is free software: you can redistribute it and/or modify
 * it under the terms of the GNU Affero General Public License as published by
 * the Free Software Foundation, either version 3 of the License, or
 * (at your option) any later version.
 *
 * This program is distributed in the hope that it will be useful,
 * but WITHOUT ANY WARRANTY; without even the implied warranty of
 * MERCHANTABILITY or FITNESS FOR A PARTICULAR PURPOSE.  See the
 * GNU Affero General Public License for more details.
 *
 * You should have received a copy of the GNU Affero General Public License
 * along with this program.  If not, see <https://www.gnu.org/licenses/>.
 */

/*
 * Finding someone's certificate. Lists everyone with a certificate (a finish that isn't a DNF or DNS), newest first,
 * and finds them by name or bib. Each links to their certificate. The list comes from the results page's data
 * (results/data) and is fetched again whenever the results change (results/stream), the same as the results page.
 */
(function () {
    'use strict';

    /** How often to check for new finishers when the stream isn't available. */
    const POLL_INTERVAL = 30000;

    const page = {
        data: null,
        search: '',
    };

    function element(tag, className, text) {
        const output = document.createElement(tag);
        if (className) {
            output.className = className;
        }
        if (text !== undefined && text !== null) {
            output.textContent = text;
        }
        return output;
    }

    function pad(value) {
        return value < 10 ? `0${value}` : `${value}`;
    }

    /** A time like 1:02:03 or 02:03. */
    function formatTime(seconds) {
        const hour = Math.floor(seconds / 3600);
        const minutes = pad(Math.floor((seconds % 3600) / 60));
        const sec = pad(Math.floor(seconds % 60));
        return hour > 0 ? `${hour}:${minutes}:${sec}` : `${minutes}:${sec}`;
    }

    function isDnfOrDns(result) {
        return result.type === 3 || result.type >= 30;
    }

    /**
     * Everyone with a certificate: each runner's finish, or for events with laps their last lap finished, the same
     * result their certificate is printed from. Newest finish first.
     */
    function finishers() {
        const byBib = new Map();
        for (const result of Object.values(page.data.results).flat()) {
            if (!result.finish || isDnfOrDns(result)) {
                continue;
            }
            const current = byBib.get(result.bib);
            if (current === undefined || result.occurence > current.occurence) {
                byBib.set(result.bib, result);
            }
        }
        return Array.from(byBib.values()).sort((a, b) => (b.local_time || '').localeCompare(a.local_time || ''));
    }

    /** Whether a finisher matches the search: part of their name, or their bib. */
    function matches(result) {
        if (page.search === '') {
            return true;
        }
        const name = `${result.first} ${result.last}`.toLocaleLowerCase();
        return name.indexOf(page.search) >= 0 || result.bib.toLocaleLowerCase() === page.search;
    }

    function render() {
        const ev = page.data.event || { name: '', date: '', ranking: 'gun' };
        document.title = `Chronokeep - ${ev.name} Certificates`;
        document.getElementById('title').textContent = `${ev.name} Certificates`;
        document.getElementById('date').textContent = ev.date;
        const all = finishers();
        const shown = all.filter(matches);
        const list = document.getElementById('finishers');
        list.replaceChildren();
        for (const result of shown) {
            const item = element('a', 'list-group-item list-group-item-action d-flex justify-content-between align-items-center gap-3');
            item.href = encodeURIComponent(result.bib);
            const who = element('div');
            who.appendChild(element('div', 'fw-semibold', result.anonymous ? `Bib ${result.bib}` : `${result.first} ${result.last}`.trim()));
            who.appendChild(element('div', 'small text-secondary', [`Bib ${result.bib}`, result.distance].filter(part => part).join(' · ')));
            item.appendChild(who);
            const chip = ev.ranking === 'chip';
            item.appendChild(element('div', 'text-nowrap', formatTime(chip ? result.chip_seconds : result.seconds)));
            list.appendChild(item);
        }
        list.classList.toggle('hidden', shown.length === 0);
        const none = document.getElementById('none');
        none.textContent = all.length === 0 ? 'No one has finished yet.' : 'No one matches your search.';
        none.classList.toggle('hidden', shown.length > 0);
    }

    // Counts fetches so only the newest one's results are used.
    let latestFetch = 0;

    /** Fetches the finishers again. The search is kept, and a failed fetch leaves the list on screen. */
    async function refresh() {
        const fetchId = ++latestFetch;
        try {
            const response = await fetch('results/data', { cache: 'no-store' });
            if (!response.ok) {
                throw new Error(`The results couldn't be fetched (${response.status}).`);
            }
            const next = await response.json();
            if (fetchId !== latestFetch) {
                return;
            }
            page.data = next;
            document.getElementById('loading').classList.add('hidden');
            document.getElementById('error').classList.add('hidden');
            document.getElementById('content').classList.remove('hidden');
            render();
        } catch (error) {
            if (page.data === null) {
                document.getElementById('loading').classList.add('hidden');
                document.getElementById('error').classList.remove('hidden');
            }
        }
    }

    /** Fetches the finishers again whenever the results change, or every POLL_INTERVAL when the stream can't be used. */
    function watchForChanges() {
        let poll = null;
        const startPolling = () => {
            if (poll === null) {
                poll = setInterval(refresh, POLL_INTERVAL);
            }
        };
        if (typeof EventSource === 'undefined') {
            startPolling();
            return;
        }
        let connectedBefore = false;
        const source = new EventSource('results/stream');
        source.addEventListener('ready', () => {
            // a second ready means the stream reconnected and may have missed a change
            if (connectedBefore) {
                refresh();
            }
            connectedBefore = true;
        });
        source.addEventListener('results', refresh);
        source.onerror = () => {
            // the browser retries dropped streams by itself; a closed one won't come back
            if (source.readyState === EventSource.CLOSED) {
                startPolling();
            }
        };
    }

    document.getElementById('searchBox').addEventListener('input', event => {
        page.search = event.target.value.trim().toLocaleLowerCase();
        if (page.data !== null) {
            render();
        }
    });

    refresh().then(() => {
        // If the first fetch failed, keep trying until the finishers load.
        if (page.data === null) {
            const retry = setInterval(async () => {
                await refresh();
                if (page.data !== null) {
                    clearInterval(retry);
                }
            }, 5000);
        }
    });
    watchForChanges();
}());
