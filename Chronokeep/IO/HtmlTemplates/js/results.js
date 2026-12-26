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
 * The results page. It works the way Chronokeep's results website does (chronokeep-web: Pages/Results.tsx, the
 * results tables, loaders/live.ts and Parts/LiveStatus.tsx), with results/data in place of the results API and
 * results/stream in place of its stream. Results are in the API's form.
 */
(function () {
    'use strict';

    /** How often to check for new results when the stream isn't available. */
    const LIVE_POLL_INTERVAL = 30000;
    /** How long the stream may go without a message (the server pings every 30 seconds) before a new one is opened. */
    const LIVE_STREAM_TIMEOUT = 75000;
    /** How recently a read must have happened for a race to count as possibly live. */
    const LIVE_WINDOW = 6 * 60 * 60 * 1000;
    /** How long a new or changed result stays tinted. Matches the fade in results.css. */
    const FRESH_FADE = 5000;
    /** How many recent results the live badge lists. */
    const RECENT_CHANGES = 10;
    /** How often the "2m ago" times in the recent results list are brought up to date. */
    const AGO_REFRESH = 15000;
    /** How many rows a results table shows on each page, until it's set to show them all. */
    const PAGE_SIZE = 25;

    const page = {
        data: null,
        search: '',
        sortBy: 0,
        // The distance tab picked. None picked shows every distance.
        selected: null,
        // When each just changed result changed, by freshKey.
        fresh: new Map(),
        recentOpen: false,
        // Each table's page, and whether it shows all its rows, by distance.
        paging: new Map(),
        // When showing every row or going back to pages: the row at the top of the screen and where it was, to keep it
        // there once the page is drawn again. When changing pages: the table to go to the top of.
        anchor: null,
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

    function allResults() {
        return page.data ? Object.values(page.data.results).flat() : [];
    }

    // ---- Times and names ----------------------------------------------------------------------------------------

    function pad(value) {
        return value < 10 ? `0${value}` : `${value}`;
    }

    /** A time like 1:02:03.4 or 02:03.4, or the segment, DNF or DNS when there's no time to show (FormatTime). */
    function formatTime(seconds, milliseconds, result, notBlank, noMillis) {
        const hour = Math.floor(seconds / 3600);
        const minutes = pad(Math.floor((seconds % 3600) / 60));
        const sec = pad(Math.floor(seconds % 60));
        const mill = Math.floor(milliseconds / 100);
        if (result.finish !== true && notBlank === true) {
            return result.segment;
        }
        if (result.type === 3 || result.type === 30) {
            return notBlank === true ? 'DNF' : '';
        }
        if (result.type === 31) {
            return notBlank === true ? 'DNS' : '';
        }
        if (noMillis === true) {
            return hour > 0 ? `${hour}:${minutes}:${sec}` : `${minutes}:${sec}`;
        }
        return hour > 0 ? `${hour}:${minutes}:${sec}.${mill}` : `${minutes}:${sec}.${mill}`;
    }

    /** Whether a result matches the search, which is part of a name or exactly a bib. */
    function matchesSearch(result, search) {
        if (search === '') {
            return true;
        }
        const name = `${result.first.toLocaleLowerCase()} ${result.last.toLocaleLowerCase()}`;
        return name.indexOf(search) >= 0 || (result.bib !== undefined && result.bib.toLocaleLowerCase() === search);
    }

    function displayName(result) {
        return result.anonymous === true ? `Bib ${result.bib}` : `${result.first} ${result.last}`;
    }

    /** The gender as shown in the tables, and whether its places should be hidden. */
    function shortGender(gender) {
        let output = gender.toLocaleUpperCase();
        let hidePlaces = false;
        if (output === 'NON-BINARY' || output === 'NON BINARY' || output === 'NONBINARY') {
            output = 'X';
        }
        if (output === 'NOT SPECIFIED') {
            hidePlaces = true;
            output = '';
        }
        output = output.substring(0, 2);
        if (output === 'U' || output === 'O' || output === 'UN' || output === 'OT' || output === 'NS') {
            hidePlaces = true;
            output = '';
        }
        if (output === 'WO') {
            output = 'W';
        }
        if (output === 'FE') {
            output = 'F';
        }
        if (output === 'MA') {
            output = 'M';
        }
        return { gender: output, hidePlaces };
    }

    /** Whether places are shown. When they aren't, they're only used to put people in order. */
    function showPlaces() {
        return page.data.event === null || page.data.event.show_places;
    }

    function isDnfOrDns(result) {
        return result.type === 3 || result.type >= 30;
    }

    /** Whether a result is from a race of laps, where every lap is a finish and doesn't mean someone's done. */
    function isLapRace(result) {
        return result.distance_type === 'time' || result.distance_type === 'backyardultra';
    }

    const LOCAL_TIME = /^(\d{4}-\d{2}-\d{2}T\d{2}:\d{2}:\d{2})(?:\.(\d+))?(Z|[+-]\d{2}:\d{2})$/;

    /** When a read happened, in milliseconds since 1970, or null if its time can't be read. */
    function readTime(localTime) {
        const match = LOCAL_TIME.exec((localTime || '').trim());
        if (match === null) {
            return null;
        }
        const fraction = match[2] ? `.${match[2].substring(0, 3).padEnd(3, '0')}` : '';
        const time = Date.parse(`${match[1]}${fraction}${match[3]}`);
        return Number.isNaN(time) ? null : time;
    }

    /** Whether the race might be live: someone is still out on the course and someone was read in the last six hours. */
    function mightBeLive(results, now) {
        const done = new Set();
        const seen = new Set();
        let recentRead = false;
        for (const result of results) {
            seen.add(result.person_id);
            if ((result.finish && !isLapRace(result)) || isDnfOrDns(result)) {
                done.add(result.person_id);
            }
            if (!isDnfOrDns(result)) {
                const time = readTime(result.local_time);
                if (time !== null && now - time < LIVE_WINDOW) {
                    recentRead = true;
                }
            }
        }
        return recentRead && done.size < seen.size;
    }

    // ---- Results that just changed ------------------------------------------------------------------------------

    // A runner can have a result at each place they're read (their start and their finish, say), so each of those is
    // compared on its own. A new read is a new result, which is tinted when it's the one shown for the runner.
    function freshKey(result) {
        return `${result.distance}|${result.person_id}|${result.location}|${result.occurence}`;
    }

    // What makes a result look different: a new read, time, place along the course, or status.
    function signature(result) {
        return [
            result.local_time, result.seconds, result.milliseconds, result.chip_seconds, result.chip_milliseconds,
            result.location, result.segment, result.occurence, result.finish, result.type,
        ].join('|');
    }

    /** Tints the results that are new or changed since the last results, for FRESH_FADE. */
    function markFresh(previous, next) {
        if (previous.length === 0) {
            return;
        }
        const before = new Map();
        for (const result of previous) {
            before.set(freshKey(result), signature(result));
        }
        const now = Date.now();
        for (const result of next) {
            const key = freshKey(result);
            if (before.get(key) !== signature(result)) {
                page.fresh.set(key, now);
            }
        }
        setTimeout(() => {
            const cutoff = Date.now() - FRESH_FADE;
            for (const [key, stamp] of page.fresh) {
                if (stamp <= cutoff) {
                    page.fresh.delete(key);
                }
            }
        }, FRESH_FADE + 50);
    }

    /** Tints a row that just changed. Rows are drawn again often, so the fade carries on from where it was. */
    function tintIfFresh(row, result) {
        const stamp = page.fresh.get(freshKey(result));
        if (stamp === undefined) {
            return;
        }
        const elapsed = Date.now() - stamp;
        if (elapsed >= FRESH_FADE) {
            return;
        }
        row.className = 'result-new';
        for (const cell of row.children) {
            cell.style.animationDelay = `-${elapsed}ms`;
        }
    }

    // ---- Sorting ------------------------------------------------------------------------------------------------

    /** Puts age groups youngest first, with "Under" groups before and "Over" groups after the rest. */
    function compareAgeGroups(g1, g2) {
        // Groups with their own names go last, by name.
        const order = group => {
            if (group.startsWith('Under')) {
                return -1;
            }
            if (group.startsWith('Over')) {
                return 1000;
            }
            const start = parseInt(group, 10);
            return Number.isNaN(start) ? 2000 : start;
        };
        return order(g1) - order(g2) || g1.localeCompare(g2);
    }

    /** Sorting by gender or age group first, as the sort menu asks. Returns 0 to fall through to the table's own order. */
    function compareGroups(a, b, sortBy) {
        if (sortBy === 1 || sortBy === 2) {
            if (a.gender !== b.gender) {
                return a.gender.localeCompare(b.gender);
            }
        }
        if (sortBy === 2 && a.age_group !== b.age_group) {
            return compareAgeGroups(a.age_group, b.age_group);
        }
        return 0;
    }

    // Results from a not ranked distance have no place.
    const NOT_RANKED = 15;

    /** Puts ranked results ahead of not ranked ones. Returns 0 when both are the same, to sort them by time. */
    function compareRankedFirst(a, b) {
        if ((a.type === NOT_RANKED) === (b.type === NOT_RANKED)) {
            return 0;
        }
        return a.type === NOT_RANKED ? 1 : -1;
    }

    function compareDistance(a, b, sortBy, rankByChip) {
        const grouped = compareGroups(a, b, sortBy);
        if (grouped !== 0) {
            return grouped;
        }
        // DNFs and DNSs go to the bottom
        if (isDnfOrDns(a) || isDnfOrDns(b)) {
            return a.type - b.type;
        }
        // finishes go to the top
        if (a.finish && !b.finish) {
            return -1;
        }
        if (!a.finish && b.finish) {
            return 1;
        }
        // ranked results come before results from a not ranked distance
        const rankedFirst = compareRankedFirst(a, b);
        if (rankedFirst !== 0) {
            return rankedFirst;
        }
        // not ranked finishers have no place to go by, so they go by the time shown
        if (a.finish && b.finish && a.type === NOT_RANKED) {
            const aSeconds = rankByChip ? a.chip_seconds : a.seconds;
            const bSeconds = rankByChip ? b.chip_seconds : b.seconds;
            if (aSeconds === bSeconds) {
                return rankByChip ? a.chip_milliseconds - b.chip_milliseconds : a.milliseconds - b.milliseconds;
            }
            return aSeconds - bSeconds;
        }
        const aSeg = a.segment.trim();
        const bSeg = b.segment.trim();
        // starts go below other results (but not below DNFs and DNSs)
        if (aSeg === 'Start' && bSeg !== 'Start') {
            return 1;
        }
        if (aSeg !== 'Start' && bSeg === 'Start') {
            return -1;
        }
        // segments named for a distance go by that distance
        if (aSeg !== bSeg) {
            if (aSeg.startsWith('Mile') && bSeg.startsWith('Mile')) {
                return Number(bSeg.substring(5)) - Number(aSeg.substring(5));
            }
            if (aSeg.startsWith('Kilometer') && bSeg.startsWith('Kilometer')) {
                return Number(bSeg.substring(10)) - Number(aSeg.substring(10));
            }
        }
        // later reads at the same place come first
        if (a.ranking === b.ranking && aSeg !== 'Start' && bSeg !== 'Start') {
            if (a.seconds === b.seconds) {
                return b.milliseconds - a.milliseconds;
            }
            return b.seconds - a.seconds;
        }
        if (a.location === b.location && a.occurence !== b.occurence) {
            return b.occurence - a.occurence;
        }
        if (a.ranking === b.ranking) {
            if (a.occurence !== b.occurence) {
                return b.occurence - a.occurence;
            }
            if (a.seconds === b.seconds) {
                return a.milliseconds - b.milliseconds;
            }
            return a.seconds - b.seconds;
        }
        return a.ranking - b.ranking;
    }

    function compareLaps(a, b, sortBy, invalidLast) {
        const grouped = compareGroups(a, b, sortBy);
        if (grouped !== 0) {
            return grouped;
        }
        if (isDnfOrDns(a) || isDnfOrDns(b)) {
            return a.type - b.type;
        }
        if (!invalidLast) {
            if (a.finish && !b.finish) {
                return -1;
            }
            if (!a.finish && b.finish) {
                return 1;
            }
        }
        const rankedFirst = compareRankedFirst(a, b);
        if (rankedFirst !== 0) {
            return rankedFirst;
        }
        if (a.ranking === b.ranking) {
            if (a.occurence !== b.occurence) {
                return b.occurence - a.occurence;
            }
            if (a.seconds === b.seconds) {
                return a.milliseconds - b.milliseconds;
            }
            return a.seconds - b.seconds;
        }
        if (invalidLast) {
            // rankings at 0 or below aren't real, so they go to the bottom
            if (a.ranking <= 0 && b.ranking > 0) {
                return 1;
            }
            if (b.ranking <= 0 && a.ranking > 0) {
                return -1;
            }
        }
        return a.ranking - b.ranking;
    }

    // ---- Pages --------------------------------------------------------------------------------------------------

    function pagingFor(distance) {
        let paging = page.paging.get(distance);
        if (paging === undefined) {
            paging = { all: false, page: 1 };
            page.paging.set(distance, paging);
        }
        return paging;
    }

    /** How many pages a table with `count` rows has. */
    function pageCount(paging, count) {
        return paging.all || count <= PAGE_SIZE ? 1 : Math.ceil(count / PAGE_SIZE);
    }

    /** A new search or sort starts each table on its first page. */
    function firstPages() {
        for (const paging of page.paging.values()) {
            paging.page = 1;
        }
    }

    /** The rows on a table's current page. A live refresh keeps the page, unless the rows no longer reach it. */
    function pageOf(distance, rows) {
        const paging = pagingFor(distance);
        paging.page = Math.min(paging.page, pageCount(paging, rows.length));
        return paging.all ? rows : rows.slice((paging.page - 1) * PAGE_SIZE, paging.page * PAGE_SIZE);
    }

    /** The first results row showing at the top of the screen, and where it is. */
    function topRow() {
        for (const row of document.querySelectorAll('#results-parent tbody tr')) {
            const box = row.getBoundingClientRect();
            if (box.bottom > 0) {
                return { key: row.dataset.row, top: box.top };
            }
        }
        return null;
    }

    /**
     * Changes a table's page, then draws the page again. When the top of the table is above the screen (the arrows
     * under it were used), it goes to the top of the table, like turning to the start of a new page.
     */
    function changePage(distance, change) {
        page.anchor = { toTopOf: distance };
        change(pagingFor(distance));
        render();
    }

    /**
     * Shows every row of a table or goes back to pages, then draws the page again. The row at the top of the screen
     * stays where it is, so the table grows or shrinks below it. If that row is no longer shown (it was on a later page),
     * it goes to the top of the table instead.
     */
    function changeShowAll(distance, change) {
        const row = topRow();
        page.anchor = row === null ? { toTopOf: distance } : { row: row.key, top: row.top, toTopOf: distance };
        change(pagingFor(distance));
        render();
    }

    /** After drawing the page again, keeps the row at the top of the screen in place, or goes to the top of the table. */
    function placeAfterPaging() {
        const anchor = page.anchor;
        page.anchor = null;
        if (anchor === null) {
            return;
        }
        // Straight there each time: Bootstrap makes scrolling smooth, which would show the rows sliding past.
        if (anchor.row !== undefined) {
            const row = Array.from(document.querySelectorAll('#results-parent tbody tr')).find(r => r.dataset.row === anchor.row);
            if (row !== undefined) {
                window.scrollBy({ top: row.getBoundingClientRect().top - anchor.top, behavior: 'instant' });
                return;
            }
        }
        const table = document.getElementById(anchor.toTopOf);
        if (table !== null && table.getBoundingClientRect().top < 0) {
            table.scrollIntoView({ block: 'start', behavior: 'instant' });
        }
    }

    function chevron(direction) {
        const svg = document.createElementNS('http://www.w3.org/2000/svg', 'svg');
        svg.setAttribute('width', '14');
        svg.setAttribute('height', '14');
        svg.setAttribute('fill', 'currentColor');
        svg.setAttribute('viewBox', '0 0 16 16');
        svg.setAttribute('aria-hidden', 'true');
        svg.style.verticalAlign = '-0.125em';
        const path = document.createElementNS('http://www.w3.org/2000/svg', 'path');
        path.setAttribute('fill-rule', 'evenodd');
        path.setAttribute('d', direction === 'left'
            ? 'M11.354 1.646a.5.5 0 0 1 0 .708L5.707 8l5.647 5.646a.5.5 0 0 1-.708.708l-6-6a.5.5 0 0 1 0-.708l6-6a.5.5 0 0 1 .708 0z'
            : 'M4.646 1.646a.5.5 0 0 1 .708 0l6 6a.5.5 0 0 1 0 .708l-6 6a.5.5 0 0 1-.708-.708L10.293 8 4.646 2.354a.5.5 0 0 1 0-.708z');
        svg.appendChild(path);
        return svg;
    }

    /** A round arrow that turns a table's page, for its title ('top') or under it ('bottom'). */
    function pageArrow(distance, count, where, direction) {
        const paging = pagingFor(distance);
        const back = direction === 'previous';
        const button = element('button', 'page-arrow');
        button.type = 'button';
        button.dataset.paging = `${where}-${direction}`;
        button.title = back ? 'Previous page' : 'Next page';
        button.setAttribute('aria-label', `${back ? 'Previous' : 'Next'} page of ${distance} results`);
        button.disabled = back ? paging.page <= 1 : paging.page >= pageCount(paging, count);
        button.appendChild(chevron(back ? 'left' : 'right'));
        button.addEventListener('click', () => changePage(distance, p => { p.page += back ? -1 : 1; }));
        return button;
    }

    /** Under a table with more than PAGE_SIZE rows: the arrows and page, and under them a button to show every row or go back to pages. */
    function pagingControls(distance, count) {
        if (count <= PAGE_SIZE) {
            return null;
        }
        const paging = pagingFor(distance);
        const pages = pageCount(paging, count);
        const output = element('div', 'results-paging');
        if (pages > 1) {
            const arrows = element('div', 'results-paging-pages');
            arrows.appendChild(pageArrow(distance, count, 'bottom', 'previous'));
            arrows.appendChild(element('span', 'results-paging-page', `Page ${paging.page} of ${pages}`));
            arrows.appendChild(pageArrow(distance, count, 'bottom', 'next'));
            output.appendChild(arrows);
        }
        const toggle = element('button', 'results-paging-toggle', paging.all ? `Show ${PAGE_SIZE} at a time` : 'Show all results');
        toggle.type = 'button';
        toggle.dataset.paging = 'toggle';
        toggle.addEventListener('click', () => changeShowAll(distance, p => {
            p.all = !p.all;
            p.page = 1;
        }));
        output.appendChild(toggle);
        return output;
    }

    // ---- Tables -------------------------------------------------------------------------------------------------

    function headerCell(text, className) {
        return element('th', className, text);
    }

    function cell(text, className) {
        return element('td', className, text);
    }

    function nameCell(result) {
        const td = element('td');
        const link = element('a', 'nav-link m-0 p-0', displayName(result));
        link.href = `part/${encodeURIComponent(result.bib)}`;
        td.appendChild(link);
        return td;
    }

    function disclaimerLink(text) {
        const th = element('th');
        const link = element('a', 'nav-link m-0 p-0', text);
        link.href = '#disclaimer';
        th.appendChild(link);
        return th;
    }

    /**
     * A table and its first row: its title (when it has one) with the course certification, and when it has more than
     * one page, arrows either side to change the page from the top. A table without a title still gets a row for the
     * arrows when it has pages.
     */
    function tableHolder(distance, columns, showTitle, count) {
        const holder = element('div', 'table-responsive-sm m-3');
        holder.id = distance;
        const table = element('table', 'table table-sm');
        const head = element('thead');
        const paging = pagingFor(distance);
        const pages = pageCount(paging, count);
        paging.page = Math.min(paging.page, pages);
        if (showTitle || pages > 1) {
            const titleRow = element('tr');
            const title = element('th', showTitle ? 'table-distance-header text-important text-center' : 'table-pages-header text-center');
            title.colSpan = columns;
            const line = element('div', 'table-title');
            const text = element('div', 'table-title-text');
            if (showTitle) {
                text.appendChild(document.createTextNode(distance));
                const certification = page.data.certifications[distance];
                if (certification !== undefined) {
                    text.appendChild(element('div', 'chronokeep-certification', `Course Certification: ${certification}`));
                }
            }
            if (pages > 1) {
                line.appendChild(pageArrow(distance, count, 'top', 'previous'));
            }
            line.appendChild(text);
            if (pages > 1) {
                line.appendChild(pageArrow(distance, count, 'top', 'next'));
            }
            title.appendChild(line);
            titleRow.appendChild(title);
            head.appendChild(titleRow);
        }
        table.appendChild(head);
        const body = element('tbody');
        table.appendChild(body);
        holder.appendChild(table);
        return { holder, head, body };
    }

    /** Keeps the result to show for each runner, using `better` to choose between two of theirs. */
    function latestByBib(results, better) {
        const byBib = new Map();
        for (const result of results) {
            const current = byBib.get(result.bib);
            if (current === undefined || better(result, current)) {
                byBib.set(result.bib, result);
            }
        }
        return Array.from(byBib.values());
    }

    /** True if `next` was read after `current`. A finish wins a tie, since it's the further point. */
    function readLater(next, current) {
        if (next.seconds !== current.seconds) {
            return next.seconds > current.seconds;
        }
        if (next.milliseconds !== current.milliseconds) {
            return next.milliseconds > current.milliseconds;
        }
        return next.finish === true && current.finish !== true;
    }

    /**
     * Each runner's latest read, with the places of their latest full loop, since places are by loops.
     * Reads before their first loop have no place. `laps` are the results that are full loops.
     */
    function latestWithLoopPlaces(results, laps) {
        const lastLap = latestByBib(laps, (next, current) => next.occurence > current.occurence);
        const lapByBib = new Map(lastLap.map(lap => [lap.bib, lap]));
        return latestByBib(results, readLater).map(result => {
            const lap = lapByBib.get(result.bib);
            return Object.assign({}, result, {
                ranking: lap === undefined ? 0 : lap.ranking,
                age_ranking: lap === undefined ? 0 : lap.age_ranking,
                gender_ranking: lap === undefined ? 0 : lap.gender_ranking,
            });
        });
    }

    function visible(results, onlyAgeGroup) {
        return results.filter(result => matchesSearch(result, page.search)
            && (onlyAgeGroup.length < 1 || result.age_group === onlyAgeGroup));
    }

    /** A distance race's table (ResultsTable). */
    function distanceTable(distance, results, showTitle, rankByChip, sortBy, onlyAgeGroup) {
        let oneTime = true;
        let showAge = false;
        let showGender = false;
        for (const result of results) {
            if (result.seconds !== result.chip_seconds || result.milliseconds !== result.chip_milliseconds) {
                oneTime = false;
            }
            if (result.gender.trim().length > 0 && result.gender !== 'Not Specified') {
                showGender = true;
            }
            if (result.age > 0 && result.age < 100) {
                showAge = true;
            }
        }
        // Someone's finish is the one to show, then their latest read. A DNF or DNS is a finish without a time.
        const later = (next, current) => next.finish !== current.finish ? next.finish : current.seconds < next.seconds;
        const shown = visible(latestByBib(results, later), onlyAgeGroup)
            .sort((a, b) => compareDistance(a, b, sortBy, rankByChip));
        const chipColumn = oneTime ? 'hidden' : 'overflow-hidden-lg col-lg text-center';
        const ageColumn = showAge ? 'overflow-hidden-lg col-sm text-center' : 'hidden';
        const genderColumn = showGender ? 'overflow-hidden-sm col-sm text-center' : 'hidden';
        const { holder, head, body } = tableHolder(distance, 10, showTitle, shown.length);
        const labels = element('tr');
        labels.appendChild(headerCell('Bib', 'overflow-hidden-sm col-md text-center'));
        labels.appendChild(headerCell('Place', 'col-sm text-center'));
        labels.appendChild(headerCell('Name', 'col-xl'));
        labels.appendChild(headerCell('Age', ageColumn));
        labels.appendChild(headerCell('Pl', ageColumn));
        labels.appendChild(headerCell('Gender', genderColumn));
        labels.appendChild(headerCell('Pl', genderColumn));
        const chipHeader = disclaimerLink(rankByChip ? 'Clock Time*' : 'Chip Time*');
        chipHeader.className = chipColumn;
        labels.appendChild(chipHeader);
        labels.appendChild(headerCell(oneTime ? 'Time' : rankByChip ? 'Chip Time' : 'Clock Time', 'col-lg text-center'));
        head.appendChild(labels);
        for (const result of pageOf(distance, shown)) {
            let rank = `${result.ranking}`;
            let ageRank = result.age_ranking < 1 ? '' : `${result.age_ranking}`;
            let genderRank = result.gender_ranking < 1 ? '' : `${result.gender_ranking}`;
            if (!showPlaces() || result.ranking < 1 || result.occurence === 0 || result.type === 3 || result.type === 30 || result.type === 31) {
                rank = ageRank = genderRank = '';
            }
            // Drop, early start, unofficial, virtual and late times are marked after the place.
            const marks = { 10: 'd', 1: 'e', 11: 'e', 2: 'u', 12: 'u', 13: 'v', 14: 'l' };
            if (marks[result.type] !== undefined) {
                rank = `${rank}${marks[result.type]}`;
            }
            const { gender, hidePlaces } = shortGender(result.gender);
            if (hidePlaces) {
                ageRank = genderRank = '';
            }
            const row = element('tr');
            row.appendChild(cell(result.bib, 'overflow-hidden-sm text-center'));
            row.appendChild(cell(rank, 'text-center'));
            row.appendChild(nameCell(result));
            row.appendChild(cell(result.age > 0 && result.age < 130 ? `${result.age}` : '', ageColumn));
            row.appendChild(cell(ageRank, ageColumn));
            row.appendChild(cell(gender, genderColumn));
            row.appendChild(cell(genderRank, genderColumn));
            // DNF and DNS are shown once, in the last column, which is never hidden.
            row.appendChild(cell(rankByChip
                ? formatTime(result.seconds, result.milliseconds, result)
                : formatTime(result.chip_seconds, result.chip_milliseconds, result), chipColumn));
            row.appendChild(cell(rankByChip
                ? formatTime(result.chip_seconds, result.chip_milliseconds, result, true)
                : formatTime(result.seconds, result.milliseconds, result, true), 'text-center'));
            row.dataset.row = `${distance}|${result.bib}`;
            tintIfFresh(row, result);
            body.appendChild(row);
        }
        const controls = pagingControls(distance, shown.length);
        if (controls !== null) {
            holder.appendChild(controls);
        }
        return holder;
    }

    /** A time based event's table, each runner's latest read, placed by their laps. People who didn't start aren't shown. */
    function timeTable(distance, results, showTitle, sortBy, onlyAgeGroup) {
        const reads = results.filter(result => !isDnfOrDns(result));
        const shown = visible(latestWithLoopPlaces(reads, reads.filter(result => result.finish === true)), onlyAgeGroup)
            .sort((a, b) => compareLaps(a, b, sortBy, true));
        const { holder, head, body } = tableHolder(distance, 9, showTitle, shown.length);
        const labels = element('tr');
        labels.appendChild(headerCell('Bib', 'overflow-hidden-sm col-md text-center'));
        labels.appendChild(headerCell('Place', 'col-sm text-center'));
        labels.appendChild(headerCell('Name', 'col-lg'));
        labels.appendChild(headerCell('Age', 'overflow-hidden-lg col-sm text-center'));
        labels.appendChild(headerCell('Pl', 'overflow-hidden-lg col-sm text-center'));
        labels.appendChild(headerCell('Gender', 'overflow-hidden-lg col-sm text-center'));
        labels.appendChild(headerCell('Pl', 'overflow-hidden-lg col-sm text-center'));
        labels.appendChild(headerCell('Time', 'col-lg text-center'));
        labels.appendChild(headerCell('', 'col-lg text-center'));
        head.appendChild(labels);
        for (const result of pageOf(distance, shown)) {
            let rank = result.ranking < 1 ? '' : `${result.ranking}`;
            let ageRank = result.age_ranking < 1 ? '' : `${result.age_ranking}`;
            let genderRank = result.gender_ranking < 1 ? '' : `${result.gender_ranking}`;
            if (!showPlaces()) {
                rank = ageRank = genderRank = '';
            }
            const { gender, hidePlaces } = shortGender(result.gender);
            if (hidePlaces) {
                ageRank = genderRank = '';
            }
            const row = element('tr');
            row.appendChild(cell(result.bib, 'overflow-hidden-sm text-center'));
            row.appendChild(cell(rank, 'text-center'));
            row.appendChild(nameCell(result));
            row.appendChild(cell(result.age > 0 && result.age < 130 ? `${result.age}` : '', 'overflow-hidden-lg text-center'));
            row.appendChild(cell(ageRank, 'overflow-hidden-lg text-center'));
            row.appendChild(cell(gender, 'overflow-hidden-lg text-center'));
            row.appendChild(cell(genderRank, 'overflow-hidden-lg text-center'));
            row.appendChild(cell(formatTime(result.seconds, result.milliseconds, result), 'text-center'));
            row.appendChild(cell(result.segment === 'Finish' ? `Lap ${result.occurence}` : result.segment, 'text-center'));
            row.dataset.row = `${distance}|${result.bib}`;
            tintIfFresh(row, result);
            body.appendChild(row);
        }
        const controls = pagingControls(distance, shown.length);
        if (controls !== null) {
            holder.appendChild(controls);
        }
        return holder;
    }

    /**
     * A backyard ultra's table (BackyardResultsTable). Runners still going show their latest read, and runners who
     * dropped out show their last completed hour. Anyone who didn't start or never completed an hour isn't shown.
     */
    function backyardTable(distance, results, showTitle, rankByChip, sortBy, onlyAgeGroup) {
        const dropped = new Set(results.filter(result => result.type === 3 || result.type === 30).map(result => result.bib));
        const didNotStart = new Set(results.filter(result => result.type === 31).map(result => result.bib));
        const reads = results.filter(result => !isDnfOrDns(result) && !didNotStart.has(result.bib));
        // A completed hour is a finish; the start of each hour is a finish with an even occurrence.
        const hours = reads.filter(result => result.finish === true && result.occurence % 2 === 1);
        const finished = new Set(hours.map(result => result.bib));
        const going = latestWithLoopPlaces(reads.filter(result => !dropped.has(result.bib)), hours);
        const out = latestWithLoopPlaces(hours.filter(result => dropped.has(result.bib) && finished.has(result.bib)), hours);
        const shown = visible(going.concat(out), onlyAgeGroup).sort((a, b) => compareLaps(a, b, sortBy, true));
        const { holder, head, body } = tableHolder(distance, 10, showTitle, shown.length);
        const labels = element('tr');
        labels.appendChild(headerCell('Bib', 'overflow-hidden-sm col-md text-center'));
        labels.appendChild(headerCell('Place', 'col-sm text-center'));
        labels.appendChild(headerCell('Name', 'col-lg'));
        labels.appendChild(headerCell('Age', 'overflow-hidden-lg col-sm text-center'));
        labels.appendChild(headerCell('Pl', 'overflow-hidden-lg col-sm text-center'));
        labels.appendChild(headerCell('Gender', 'overflow-hidden-lg col-sm text-center'));
        labels.appendChild(headerCell('Pl', 'overflow-hidden-lg col-sm text-center'));
        const firstTime = disclaimerLink(rankByChip ? 'Elapsed*' : 'Cumulative*');
        firstTime.className = 'overflow-hidden-lg col-sm text-center';
        labels.appendChild(firstTime);
        labels.appendChild(headerCell(rankByChip ? 'Cumulative' : 'Elapsed', 'col-lg text-center'));
        labels.appendChild(headerCell('', 'col-lg text-center'));
        head.appendChild(labels);
        for (const result of pageOf(distance, shown)) {
            let rank = `${result.ranking}`;
            let ageRank = result.age_ranking < 1 ? '' : `${result.age_ranking}`;
            let genderRank = result.gender_ranking < 1 ? '' : `${result.gender_ranking}`;
            if (!showPlaces() || result.ranking < 1) {
                rank = ageRank = genderRank = '';
            }
            const { gender, hidePlaces } = shortGender(result.gender);
            if (hidePlaces) {
                ageRank = genderRank = '';
            }
            const row = element('tr');
            row.appendChild(cell(result.bib, 'overflow-hidden-sm text-center'));
            row.appendChild(cell(rank, 'text-center'));
            row.appendChild(nameCell(result));
            row.appendChild(cell(result.age > 0 && result.age < 130 ? `${result.age}` : '', 'overflow-hidden-lg text-center'));
            row.appendChild(cell(ageRank, 'overflow-hidden-lg text-center'));
            row.appendChild(cell(gender, 'overflow-hidden-lg text-center'));
            row.appendChild(cell(genderRank, 'overflow-hidden-lg text-center'));
            row.appendChild(cell(!rankByChip
                ? formatTime(result.chip_seconds, result.chip_milliseconds, result)
                : formatTime(result.seconds, result.milliseconds, result), 'overflow-hidden-lg text-center'));
            row.appendChild(cell(!rankByChip
                ? formatTime(result.seconds, result.milliseconds, result)
                : formatTime(result.chip_seconds, result.chip_milliseconds, result), 'text-center'));
            // Crossing the start/finish line again at the top of an hour starts that hour; it isn't a completed one.
            const hour = Math.floor((result.occurence / 2) + 1);
            const where = result.finish === true && result.occurence % 2 === 0 ? `Start ${hour}`
                : result.segment === 'Finish' ? `Hour ${hour}` : result.segment;
            row.appendChild(cell(where, 'text-center'));
            row.dataset.row = `${distance}|${result.bib}`;
            tintIfFresh(row, result);
            body.appendChild(row);
        }
        const controls = pagingControls(distance, shown.length);
        if (controls !== null) {
            holder.appendChild(controls);
        }
        return holder;
    }

    // ---- The page -----------------------------------------------------------------------------------------------

    /** The age groups in the results, in order. */
    function sortedAgeGroups() {
        const groups = new Set();
        for (const result of allResults()) {
            // People without an age group aren't a group of their own.
            if (result.age_group.trim().length > 0) {
                groups.add(result.age_group);
            }
        }
        return Array.from(groups).sort(compareAgeGroups);
    }

    /** The sort menu: ranking, gender, age group, then one entry for each age group to show only it. */
    function renderSortOptions(ageGroups) {
        const sort = document.getElementById('sort');
        const options = ['Sort by Ranking', 'Sort by Gender', 'Sort by Age Group'].concat(ageGroups.map(group => `Show Only: ${group}`));
        const current = Array.from(sort.options).map(option => option.textContent);
        if (current.join('\n') === options.join('\n')) {
            return;
        }
        const picked = sort.selectedIndex >= 0 ? sort.options[sort.selectedIndex].textContent : options[0];
        sort.replaceChildren();
        options.forEach((label, index) => {
            const option = element('option', null, label);
            option.value = `${index}`;
            sort.appendChild(option);
        });
        // An age group that's gone from the results falls back to sorting by ranking.
        const keep = options.indexOf(picked);
        sort.selectedIndex = keep >= 0 ? keep : 0;
        page.sortBy = sort.selectedIndex;
    }

    function render() {
        const data = page.data;
        const ev = data.event || { name: '', date: '', type: 'distance', ranking: 'gun' };
        document.title = `Chronokeep - ${ev.name} Results`;
        document.getElementById('title').textContent = `${ev.name} Results`;
        document.getElementById('date').textContent = ev.date;
        const distances = Object.keys(data.results);
        const certification = document.getElementById('certification');
        const single = distances.length === 1 ? data.certifications[distances[0]] : undefined;
        certification.textContent = single !== undefined ? `Course Certification: ${single}` : '';
        certification.classList.toggle('hidden', single === undefined);
        document.getElementById('results-section').classList.toggle('hidden', distances.length === 0);
        document.getElementById('no-results').classList.toggle('hidden', distances.length !== 0);
        if (distances.length > 0) {
            renderResults(ev, distances);
        }
        placeAfterPaging();
        renderLive();
    }

    function renderResults(ev, distances) {
        const data = page.data;
        const ageGroups = sortedAgeGroups();
        renderSortOptions(ageGroups);
        let sortBy = page.sortBy;
        let onlyAgeGroup = '';
        if (sortBy > 2) {
            onlyAgeGroup = ageGroups[sortBy - 3] || '';
            sortBy = 1;
        }
        // The website's ranking switch isn't here, so times are ranked the way the event is set.
        const rankByChip = ev.ranking === 'chip';
        let oneTime = true;
        for (const result of allResults()) {
            if (result.seconds !== result.chip_seconds || result.milliseconds !== result.chip_milliseconds) {
                oneTime = false;
            }
        }
        // While searching, only the distances where someone matches are shown.
        const shown = distances.filter(distance => data.results[distance].some(result => matchesSearch(result, page.search)));
        const active = page.selected !== null && shown.includes(page.selected) ? page.selected : null;
        const tabs = document.getElementById('tabs');
        tabs.replaceChildren();
        if (distances.length > 1) {
            for (const distance of shown) {
                const item = element('li', 'nav-item');
                const isSelected = active === distance;
                const button = element('button', isSelected ? 'nav-link active text-important h5 text-dark' : 'nav-link text-important h5 text-secondary', distance);
                button.type = 'button';
                button.setAttribute('aria-pressed', isSelected ? 'true' : 'false');
                // Clicking the picked tab clears it, clicking any other picks that one instead.
                button.addEventListener('click', () => {
                    page.selected = page.selected === distance ? null : distance;
                    render();
                });
                item.appendChild(button);
                tabs.appendChild(item);
            }
        }
        const parent = document.getElementById('results-parent');
        parent.replaceChildren();
        if (shown.length === 0) {
            const none = element('div', 'text-center p-4');
            none.appendChild(element('h2', null, 'No one matches your search.'));
            parent.appendChild(none);
        }
        const showTitle = distances.length > 1;
        for (const distance of shown.filter(distance => active === null || active === distance)) {
            const results = data.results[distance];
            // A mixed event says how each distance is scored.
            const type = ev.type === 'mixed' ? (data.types || {})[distance] || 'distance' : ev.type;
            if (type === 'time') {
                parent.appendChild(timeTable(distance, results, showTitle, sortBy, onlyAgeGroup));
            } else if (type === 'backyardultra') {
                parent.appendChild(backyardTable(distance, results, showTitle, rankByChip, sortBy, onlyAgeGroup));
            } else {
                parent.appendChild(distanceTable(distance, results, showTitle, rankByChip, sortBy, onlyAgeGroup));
            }
        }
        let disclaimer = rankByChip
            ? '*Results are ranked based upon the Chip Time and not the Clock Time.'
            : '*Results are ranked based upon the Clock Time and not the Chip Time.';
        if (ev.ranking === 'mixed') {
            disclaimer = '*Top 3 results are ranked by Clock Time, all other results ranked by Chip Time.';
        }
        if (ev.type === 'backyardultra') {
            disclaimer = rankByChip
                ? '*Results are ranked based upon the Cumulative Time and not the Elapsed Time.'
                : '*Results are ranked based upon the Elapsed Time and not the Cumulative Time.';
        }
        const disclaimerBox = document.getElementById('disclaimer');
        disclaimerBox.textContent = disclaimer;
        disclaimerBox.classList.toggle('hidden', oneTime);
    }

    // ---- The live badge -----------------------------------------------------------------------------------------

    /** The most recent reads, newest first: who most recently finished or passed a timing location. */
    function recentChanges(rankByChip) {
        const reads = [];
        for (const result of allResults()) {
            if (isDnfOrDns(result)) {
                continue;
            }
            const at = readTime(result.local_time);
            if (at !== null) {
                reads.push({ result, at });
            }
        }
        reads.sort((a, b) => b.at - a.at);
        return reads.slice(0, RECENT_CHANGES).map(({ result, at }) => {
            const chip = rankByChip && result.finish;
            const where = result.segment || result.location;
            return {
                name: result.anonymous ? `Bib ${result.bib}` : `${result.first} ${result.last}`.trim() || `Bib ${result.bib}`,
                detail: result.finish && !isLapRace(result) ? `Finished ${result.distance}`.trim() : [where, result.distance].filter(part => part).join(' · '),
                time: formatTime(chip ? result.chip_seconds : result.seconds, chip ? result.chip_milliseconds : result.milliseconds, result, false, true),
                at,
                link: `part/${encodeURIComponent(result.bib)}`,
            };
        });
    }

    /** How long ago something happened, like "just now", "45s ago", "12m ago" or "2h 5m ago". */
    function timeAgo(at, now) {
        const seconds = Math.max(0, Math.floor((now - at) / 1000));
        if (seconds < 10) {
            return 'just now';
        }
        if (seconds < 60) {
            return `${seconds}s ago`;
        }
        const minutes = Math.floor(seconds / 60);
        if (minutes < 60) {
            return `${minutes}m ago`;
        }
        const hours = Math.floor(minutes / 60);
        return minutes % 60 > 0 ? `${hours}h ${minutes % 60}m ago` : `${hours}h ago`;
    }

    /** While the race might be live, a badge in the corner says the page updates by itself and lists the latest results. */
    function renderLive() {
        const status = document.getElementById('live-status');
        const live = page.data !== null && mightBeLive(allResults(), Date.now());
        status.classList.toggle('hidden', !live);
        status.replaceChildren();
        if (!live) {
            page.recentOpen = false;
            return;
        }
        const changes = recentChanges(page.data.event !== null && page.data.event.ranking === 'chip');
        const showing = page.recentOpen && changes.length > 0;
        if (showing) {
            const now = Date.now();
            const list = element('div', 'live-recent shadow');
            list.id = 'live-recent';
            list.appendChild(element('div', 'live-recent-title', 'Latest results'));
            const items = element('ol', 'live-recent-list');
            items.setAttribute('aria-live', 'polite');
            items.setAttribute('aria-label', 'Latest results');
            for (const change of changes) {
                const item = element('li', 'live-recent-item');
                const main = element('div', 'live-recent-main');
                const name = element('a', 'live-recent-name', change.name);
                name.href = change.link;
                main.appendChild(name);
                main.appendChild(element('span', 'live-recent-time', change.time));
                const sub = element('div', 'live-recent-sub');
                sub.appendChild(element('span', null, change.detail));
                sub.appendChild(element('span', 'live-recent-ago', timeAgo(change.at, now)));
                item.appendChild(main);
                item.appendChild(sub);
                items.appendChild(item);
            }
            list.appendChild(items);
            status.appendChild(list);
        }
        const badge = element(changes.length > 0 ? 'button' : 'div', changes.length > 0 ? 'live-badge live-badge-button shadow-sm' : 'live-badge shadow-sm');
        const dot = element('span', 'live-dot');
        dot.setAttribute('aria-hidden', 'true');
        badge.appendChild(dot);
        badge.appendChild(element('span', 'live-label', 'Live'));
        badge.appendChild(element('span', 'live-detail', 'Results update automatically'));
        if (changes.length > 0) {
            badge.type = 'button';
            badge.title = showing ? 'Hide the latest results' : 'Show the latest results';
            badge.setAttribute('aria-expanded', showing ? 'true' : 'false');
            badge.setAttribute('aria-controls', 'live-recent');
            const caret = element('span', showing ? 'live-caret live-caret-open' : 'live-caret');
            caret.setAttribute('aria-hidden', 'true');
            badge.appendChild(caret);
            badge.addEventListener('click', () => {
                page.recentOpen = !page.recentOpen;
                renderLive();
            });
        } else {
            badge.title = 'This page updates as new results come in';
        }
        status.appendChild(badge);
    }

    // ---- Fetching -----------------------------------------------------------------------------------------------

    // Counts fetches so only the newest one's results are used.
    let latestFetch = 0;

    async function fetchResults() {
        const response = await fetch('results/data', { cache: 'no-store' });
        if (!response.ok) {
            throw new Error(`The results couldn't be fetched (${response.status}).`);
        }
        return response.json();
    }

    /** Fetches the results again. The page keeps its search, sort and tab, and a failed fetch leaves the results on screen. */
    async function refresh() {
        const fetchId = ++latestFetch;
        try {
            const next = await fetchResults();
            if (fetchId !== latestFetch) {
                return;
            }
            const previous = allResults();
            page.data = next;
            markFresh(previous, allResults());
            showContent();
            render();
        } catch (error) {
            if (page.data === null) {
                document.getElementById('loading').classList.add('hidden');
                document.getElementById('error').classList.remove('hidden');
            }
        }
    }

    function showContent() {
        document.getElementById('loading').classList.add('hidden');
        document.getElementById('error').classList.add('hidden');
        document.getElementById('content').classList.remove('hidden');
    }

    /**
     * Fetches the results again whenever they change. The server's stream says when, and if it drops and reconnects
     * they're fetched again since a change may have been missed. A stream that goes quiet is replaced, and if the
     * stream can't be used at all, the results are checked every LIVE_POLL_INTERVAL instead.
     */
    function watchForChanges() {
        let poll = null;
        const startPolling = () => {
            if (poll === null) {
                poll = setInterval(refresh, LIVE_POLL_INTERVAL);
            }
        };
        if (typeof EventSource === 'undefined') {
            startPolling();
            return;
        }
        let source = null;
        let watchdog = null;
        let connectedBefore = false;
        const heard = () => {
            if (watchdog !== null) {
                clearTimeout(watchdog);
            }
            watchdog = setTimeout(() => {
                watchdog = null;
                if (source !== null) {
                    source.close();
                }
                connect();
            }, LIVE_STREAM_TIMEOUT);
        };
        const connect = () => {
            const current = new EventSource('results/stream');
            source = current;
            current.addEventListener('ready', () => {
                heard();
                // a second ready means the stream reconnected and may have missed a change
                if (connectedBefore) {
                    refresh();
                }
                connectedBefore = true;
            });
            current.addEventListener('results', () => {
                heard();
                refresh();
            });
            current.addEventListener('ping', heard);
            current.onerror = () => {
                // the browser retries dropped streams by itself; a closed one won't come back
                if (current.readyState === EventSource.CLOSED) {
                    if (watchdog !== null) {
                        clearTimeout(watchdog);
                        watchdog = null;
                    }
                    startPolling();
                }
            };
            heard();
        };
        connect();
    }

    // ---- Start --------------------------------------------------------------------------------------------------

    document.getElementById('searchBox').addEventListener('input', event => {
        page.search = event.target.value.trim().toLocaleLowerCase();
        firstPages();
        if (page.data !== null) {
            render();
        }
    });
    document.getElementById('sort').addEventListener('change', event => {
        page.sortBy = event.target.selectedIndex;
        firstPages();
        if (page.data !== null) {
            render();
        }
    });
    // Escape closes the latest results list.
    window.addEventListener('keydown', event => {
        if (event.key === 'Escape' && page.recentOpen) {
            page.recentOpen = false;
            renderLive();
        }
    });
    // Keeps "2m ago" current while the list is open, and the badge right as the race ends.
    setInterval(() => {
        if (page.data !== null) {
            renderLive();
        }
    }, AGO_REFRESH);

    refresh().then(() => {
        // If the first fetch failed, keep trying until the results load.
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
