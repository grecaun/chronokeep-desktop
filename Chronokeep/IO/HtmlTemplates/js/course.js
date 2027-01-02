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
 * Shows the course on a runner's page: the map, where the runner might be, and the elevation. The map is a picture the
 * app draws, so it can't be moved, and nothing here needs the internet. Working out distances and where someone is
 * comes from Chronokeep's results website (course.ts and coursePosition.ts), so keep it the same as those.
 */
(function () {
    'use strict';

    /** How often the runner is moved. */
    const MOVE_INTERVAL = 5000;
    /** How often to check for new results when the stream isn't available. */
    const LIVE_POLL_INTERVAL = 30000;
    /** How long the stream may go without a message (the server pings every 30 seconds) before a new one is opened. */
    const LIVE_STREAM_TIMEOUT = 75000;
    /** How recently someone must have been read to guess where they are. */
    const LIVE_WINDOW = 6 * 60 * 60 * 1000;
    /** How long before a map that couldn't be loaded is tried again. */
    const MAP_RETRY = 30000;
    /** Narrower than this shows the picture for phones. */
    const NARROW = 560;
    /** How far apart names on the map are kept. */
    const LABEL_GAP = 2;
    /** How many pixels to the right of the way it's run the line is drawn. */
    const LINE_OFFSET = 2.5;

    // ---- Distances along the course -----------------------------------------------------------------------------

    // The line has each loop on it once, however many times it's run. "along" is how far along that drawn line a spot
    // is, and "meters" is how far into the race it is, counting every time through each loop. Everything is in meters.

    const LOCATION_FINISH = -2;
    const EARTH_RADIUS = 6371008.8;
    // A line further than this from the official distance, as a part of it, is measured as drawn.
    const FIT_LIMIT = 0.1;
    // Closer than this is the same spot on the line.
    const SAME_SPOT = 1;
    // A line whose ends are closer than this is a loop.
    const CLOSED = 100;

    /** Gets how many meters are in a unit of distance, or 0 if it isn't a known one. */
    function unitMeters(unit) {
        switch (unit) {
            case 'mi':
                return 1609.344;
            case 'km':
                return 1000;
            case 'm':
                return 1;
            case 'yd':
                return 0.9144;
            case 'ft':
                return 0.3048;
            default:
                return 0;
        }
    }

    /** Finds how many meters apart two places are. */
    function metersBetween(a, b) {
        const radians = Math.PI / 180;
        const lat = (b[1] - a[1]) * radians;
        const lon = (b[0] - a[0]) * radians;
        const h = Math.sin(lat / 2) ** 2 + Math.cos(a[1] * radians) * Math.cos(b[1] * radians) * Math.sin(lon / 2) ** 2;
        return 2 * EARTH_RADIUS * Math.asin(Math.sqrt(h));
    }

    /** Gets the course ready to use from what the server sent: works out how far along the line each of its points is. */
    function readCourse(data) {
        const alongs = [];
        let length = 0;
        data.line.forEach((spot, index) => {
            length += index > 0 ? metersBetween(data.line[index - 1], spot) : 0;
            alongs.push(length);
        });
        // waypoints from other programs don't have a distance
        const pins = data.pins.filter(pin => pin.meters > 0 && pin.along >= 0 && pin.along <= length + SAME_SPOT);
        const heights = data.heights !== null && data.heights.length > 1 ? data.heights : null;
        return { line: data.line, alongs, length, pins, heights };
    }

    /** Finds the place on the map that's some way along the line. */
    function placeAt(course, along) {
        const { line, alongs } = course;
        let index = alongs.findIndex(x => x >= along);
        if (index < 0) {
            index = line.length - 1;
        }
        if (0 === index) {
            return line[0];
        }
        const part = alongs[index] - alongs[index - 1];
        const fraction = part > 0 ? (along - alongs[index - 1]) / part : 0;
        const [a, b] = [line[index - 1], line[index]];
        return [a[0] + (b[0] - a[0]) * fraction, a[1] + (b[1] - a[1]) * fraction];
    }

    /** Gets the part of the line between two spots along it. */
    function lineBetween(course, from, to) {
        const inside = course.line.filter((_, index) => course.alongs[index] > from && course.alongs[index] < to);
        return [placeAt(course, from), ...inside, placeAt(course, to)];
    }

    /** Gets the loop that's one lap of a time based race: the only one at the finish. */
    function lapLoop(course) {
        const loops = course.pins.filter(pin => pin.loop > 0 && LOCATION_FINISH === pin.location);
        return 1 === loops.length ? loops[0] : null;
    }

    // Splits one time through a part of the line up at the spots whose distances are known. Everything between two of them
    // is spread out evenly.
    function pass(from, to, start, length, points, lap, laps) {
        const output = [];
        let last = { along: from, meters: 0 };
        const ends = points.map(pin => ({ along: pin.along, meters: pin.meters })).sort((a, b) => a.along - b.along);
        for (const next of [...ends, { along: to, meters: length }]) {
            const inside = next.along === to || (next.along < to && next.meters < length);
            if (inside === true && next.along > last.along && next.meters > last.meters) {
                output.push({ from: last.along, to: next.along, start: start + last.meters, end: start + next.meters, lap, laps });
                last = next;
            }
        }
        return output;
    }

    /**
     * Finds how many times a course without any loops marked on it is run. It's more than once when it ends where it starts and
     * the official distance is that many times as long.
     */
    function repeats(course, official) {
        const { line, length, pins } = course;
        const times = Math.round(official / length);
        const loops = pins.some(pin => pin.loop > 0) || metersBetween(line[0], line[line.length - 1]) > CLOSED;
        return loops === false && times > 1 && Math.abs(times * length - official) <= length * FIT_LIMIT ? times : 1;
    }

    /**
     * Works out the race from its course: which part of the line is run when, with every time through each loop.
     * @param official How long the distance is, or 0 if that isn't known.
     * @param laps Whether the race is laps of the course. Then this is one lap of it.
     */
    function runCourse(course, official, laps) {
        const lap = laps === true ? lapLoop(course) : null;
        if (null !== lap) {
            const meters = official > 0 ? official : lap.meters;
            return { legs: pass(lap.start, lap.along, 0, meters, course.pins.filter(pin => pin.inLoop === lap.loop), 0, 0), meters };
        }
        const times = repeats(course, official);
        if (times > 1) {
            const meters = official / times;
            const legs = Array.from({ length: times }, (_, i) => pass(0, course.length, i * meters, meters, course.pins, i + 1, times));
            return { legs: legs.flat(), meters: official };
        }
        const loops = course.pins.filter(pin => pin.loop > 0 && pin.along > pin.start).sort((a, b) => a.start - b.start);
        const inLoop = (along) => loops.some(loop => along > loop.start + SAME_SPOT && along < loop.along - SAME_SPOT);
        const drawn = loops.reduce((sum, loop) => sum + (loop.times - 1) * (loop.along - loop.start), course.length);
        const fits = official > 0 && Math.abs(drawn - official) <= official * FIT_LIMIT;
        // Places whose distances are known. The end only is when the line is as long as it's supposed to be.
        const known = course.pins
            .filter(pin => 0 === pin.loop && 0 === pin.inLoop && !inLoop(pin.along) && pin.along < course.length - SAME_SPOT)
            .sort((a, b) => a.along - b.along);
        known.push({ along: course.length, meters: fits === true ? official : null });
        const legs = [];
        let along = 0;
        let meters = 0;
        for (const next of known) {
            if (next.along <= along || (null !== next.meters && next.meters <= meters)) {
                continue;
            }
            const between = loops.filter(loop => loop.start >= along - SAME_SPOT && loop.along <= next.along + SAME_SPOT);
            const looped = between.reduce((sum, loop) => sum + loop.times * loop.meters, 0);
            const free = between.reduce((sum, loop) => sum - (loop.along - loop.start), next.along - along);
            const left = null === next.meters ? free : next.meters - meters - looped;
            const scale = free > SAME_SPOT && left > 0 ? left / free : 1;
            const follow = (to) => {
                if (to > along) {
                    legs.push({ from: along, to, start: meters, end: meters + (to - along) * scale, lap: 0, laps: 0 });
                    meters += (to - along) * scale;
                    along = to;
                }
            };
            for (const loop of between) {
                follow(loop.start);
                for (let time = 1; time <= loop.times; time++) {
                    legs.push(...pass(loop.start, loop.along, meters, loop.meters, course.pins.filter(pin => pin.inLoop === loop.loop), time, loop.times));
                    meters += loop.meters;
                }
                along = Math.max(along, loop.along);
            }
            follow(next.along);
        }
        return { legs, meters };
    }

    /** Finds the spot along the line that's some way into the race. Where a loop ends it's the end of that time through it. */
    function spotAt(run, meters) {
        if (0 === run.legs.length) {
            return null;
        }
        const leg = run.legs.find(x => meters <= x.end + SAME_SPOT) ?? run.legs[run.legs.length - 1];
        const fraction = Math.min(1, Math.max(0, (meters - leg.start) / (leg.end - leg.start)));
        return { along: leg.from + (leg.to - leg.from) * fraction, lap: leg.lap, laps: leg.laps };
    }

    /** Gets the parts of the line that are loops. */
    function loopParts(course) {
        return course.pins.filter(pin => pin.loop > 0 && pin.along > pin.start).map(pin => ({ from: pin.start, to: pin.along }));
    }

    /** Finds how high a spot along the line is. */
    function heightAt(course, along) {
        const heights = course.heights ?? [0, 0];
        const place = Math.min(heights.length - 1, Math.max(0, along / course.length * (heights.length - 1)));
        const before = Math.min(Math.floor(place), heights.length - 2);
        return heights[before] + (heights[before + 1] - heights[before]) * (place - before);
    }

    /**
     * Adds up how far the race goes up and down, counting every time through each loop. Heights are averaged with the ones
     * around them first, since they wobble a little and every wobble would count as climbing.
     */
    function climb(course, run) {
        const heights = course.heights ?? [];
        const smooth = heights.map((_, index) => {
            const near = heights.slice(Math.max(0, index - 2), index + 3);
            return near.reduce((sum, x) => sum + x, 0) / near.length;
        });
        let up = 0;
        let down = 0;
        for (let i = 1; i < smooth.length; i++) {
            const middle = (i - 0.5) / (smooth.length - 1) * course.length;
            const times = run.legs.filter(leg => middle > leg.from && middle <= leg.to).length;
            up += Math.max(0, smooth[i] - smooth[i - 1]) * times;
            down += Math.max(0, smooth[i - 1] - smooth[i]) * times;
        }
        return { up, down };
    }

    // ---- Where the runner is ------------------------------------------------------------------------------------

    /** Whether a result marks its runner DNF (3 or 30) or DNS (31) rather than being a read. */
    function isDnfOrDns(result) {
        return result.type === 3 || result.type >= 30;
    }

    /** When a read happened, in milliseconds since the epoch, or null if that isn't known. */
    function readTime(localTime) {
        // Dates only promise to read three digits of a second.
        const time = Date.parse((localTime || '').replace(/(\.\d{3})\d+/, '$1'));
        return Number.isNaN(time) ? null : time;
    }

    // Someone this many times later than expected has most likely stopped, so where they are isn't guessed anymore.
    const OVERDUE = 3;
    // Readers closer than this share a pin.
    const SAME_PLACE = 15;
    const isLaps = (eventType) => 'time' === eventType || 'backyardultra' === eventType;
    // Results of time based races start with how far that is, such as "3.1 mi - Lap 2".
    const lapName = (name) => name.trim().replace(/^[\d.,]+ \w+ - /, '');
    // Takes the number of the lap, or of the time through a loop, off the end of a name.
    function splitName(name) {
        const match = /^(.*\S)\s+(\d+)$/.exec(name.trim());
        return null === match ? { base: name.trim(), number: 0 } : { base: match[1], number: Number(match[2]) };
    }

    const segmentMeters = (segment) => segment.distance_value * unitMeters(segment.distance_unit);
    // How far into a lap each of its segments is.
    function lapSegments(segments, run) {
        const output = new Map();
        for (const segment of segments) {
            const meters = segmentMeters(segment);
            const { base } = splitName(segment.name);
            const names = [segment.name.trim(), base];
            for (const name of names) {
                if ('Finish' !== name && meters > 0 && meters < run.meters - 1 && meters < (output.get(name) ?? Infinity)) {
                    output.set(name, meters);
                }
            }
        }
        return output;
    }

    /** Finds where on the course each time someone was read was, in order. Ones that aren't at a known distance are left out. */
    function readsOf(results, segments, run, eventType) {
        const output = [];
        const inLap = isLaps(eventType) ? lapSegments(segments, run) : new Map();
        const sorted = results.filter(res => !isDnfOrDns(res)).sort((a, b) => a.seconds - b.seconds || a.milliseconds - b.milliseconds);
        let finishes = 0;
        for (const result of sorted) {
            const name = lapName(result.segment);
            const { base, number } = splitName(name);
            if ('Start' === name || (isLaps(eventType) && 'Start' === base)) {
                output.push({ result, lap: Math.max(1, number), meters: 0, resting: false });
            }
            else if (isLaps(eventType)) {
                if (inLap.has(name) || inLap.has(base)) {
                    output.push({ result, lap: Math.max(1, number), meters: inLap.get(name) ?? inLap.get(base) ?? 0, resting: false });
                }
                else if (result.finish === true || 'Hour' === base || 'Lap' === base) {
                    finishes++;
                    output.push({ result, lap: number > 0 ? number : finishes, meters: run.meters, resting: 'backyardultra' === eventType });
                }
            }
            else {
                const segment = segments.find(seg => seg.name.trim() === result.segment.trim());
                const meters = undefined !== segment ? segmentMeters(segment) : result.finish === true ? run.meters : 0;
                if (meters > 0) {
                    output.push({ result, lap: 1, meters: Math.min(meters, run.meters), resting: false });
                }
            }
        }
        return output;
    }

    /**
     * Estimates where someone who's out on the course is, from their pace. It never goes past the next reader, since they
     * haven't been read there.
     * @param now The time, in milliseconds since the epoch.
     * @returns Where they are, or null when they aren't out on the course or it can't be known.
     */
    function estimatePosition(results, reads, segments, run, eventType, now) {
        const finished = isLaps(eventType) === false && results.some(res => res.finish === true);
        if (finished === true || results.some(isDnfOrDns) || 0 === reads.length) {
            return null;
        }
        const last = reads[reads.length - 1];
        const seen = readTime(last.result.local_time);
        if (last.resting === true || null === seen || now - seen > LIVE_WINDOW) {
            return null;
        }
        const total = (read) => (read.lap - 1) * run.meters + read.meters;
        const time = (result) => result.seconds + result.milliseconds / 1000;
        // Everyone's chip time starts when they do, even if their start wasn't read.
        const chip = reads[0].result.chip_seconds + reads[0].result.chip_milliseconds / 1000;
        const parts = [];
        if (total(reads[0]) > 0) {
            parts.push({ seconds: chip, meters: total(reads[0]) });
        }
        for (let i = 1; i < reads.length; i++) {
            const part = { seconds: time(reads[i].result) - time(reads[i - 1].result), meters: total(reads[i]) - total(reads[i - 1]) };
            // waiting for the next hour isn't running
            if (part.meters > 0 && part.seconds > 0 && reads[i - 1].resting === false) {
                parts.push(part);
            }
        }
        if (0 === parts.length) {
            return null;
        }
        // The same way the page estimates when they'll be at the next segment: people who are slowing down keep slowing down.
        const latest = parts[parts.length - 1].seconds / parts[parts.length - 1].meters;
        const overall = parts.reduce((sum, part) => sum + part.seconds, 0) / parts.reduce((sum, part) => sum + part.meters, 0);
        const pace = latest < overall ? latest : latest + (latest - overall);
        const lapDone = isLaps(eventType) && last.meters >= run.meters;
        const lap = lapDone === true ? last.lap + 1 : last.lap;
        const from = lapDone === true ? 0 : last.meters;
        const stops = isLaps(eventType) ? Array.from(lapSegments(segments, run).values()) : segments.map(segmentMeters);
        const next = stops.reduce((least, stop) => stop > from + 1 && stop < least ? stop : least, run.meters);
        const run_for = Math.max(0, now - seen) / 1000 / pace;
        if (next <= from || run_for > (next - from) * OVERDUE) {
            return null;
        }
        const meters = Math.min(next, from + run_for);
        const spot = spotAt(run, meters);
        if (null === spot) {
            return null;
        }
        return {
            along: spot.along,
            meters,
            lap: isLaps(eventType) ? lap : spot.lap,
            laps: isLaps(eventType) ? 0 : spot.laps,
            due: from + run_for >= next,
        };
    }

    /**
     * Finds how far into the race, or the lap, someone's been. It's where they might be, or where they were last read when that
     * isn't known.
     */
    function doneMeters(reads, estimate) {
        return estimate?.meters ?? (reads.length === 0 ? 0 : reads[reads.length - 1].meters);
    }

    /** Finds how far along the line that is, this time through when they're in a loop. */
    function doneAlong(run, reads, estimate) {
        return estimate?.along ?? spotAt(run, doneMeters(reads, estimate))?.along ?? 0;
    }

    /** Whether someone's been to a marker, this time through when they're in a loop. */
    function isPassed(marker, done) {
        return marker.items.some(item => item.result !== null && item.along <= done + SAME_PLACE);
    }

    /** Shortens names that only have different numbers, such as "Loop 1", "Loop 2" and "Loop 3" to "Loop 1-3". */
    function shortNames(names) {
        const groups = [];
        for (const name of names) {
            const { base, number } = splitName(name);
            const group = groups.find(x => x.base === base && x.last > 0 && x.last + 1 === number);
            if (undefined !== group) {
                group.last = number;
            }
            else {
                groups.push({ base, first: number, last: number });
            }
        }
        return groups.map(x => 0 === x.last ? x.base : x.first === x.last ? `${x.base} ${x.first}` : `${x.base} ${x.first}-${x.last}`).join(', ');
    }

    /** Finds the places to mark on the course. Ones that are in the same place, such as every time through a loop, share one. */
    function markersOf(course, run, segments, reads, eventType) {
        const items = [];
        const add = (name, meters, found) => {
            const spot = spotAt(run, meters);
            if (null === spot) {
                return;
            }
            if (0 === found.length) {
                items.push({ name, along: spot.along, meters, result: null });
            }
            for (const read of found) {
                items.push({ name: isLaps(eventType) ? lapName(read.result.segment) : name, along: spot.along, meters, result: read.result });
            }
        };
        add('Start', 0, []);
        if (isLaps(eventType)) {
            const added = new Set();
            for (const [name, meters] of lapSegments(segments, run)) {
                if (!added.has(meters)) {
                    added.add(meters);
                    add(name, meters, reads.filter(read => read.meters === meters));
                }
            }
        }
        else {
            const sorted = segments.filter(seg => 'Finish' !== seg.name.trim()).sort((a, b) => segmentMeters(a) - segmentMeters(b));
            for (const segment of sorted) {
                const meters = segmentMeters(segment);
                if (meters > 0 && meters <= run.meters + 1) {
                    add(segment.name.trim(), meters, reads.filter(read => read.result.segment.trim() === segment.name.trim()));
                }
            }
        }
        add('Finish', run.meters, reads.filter(read => read.meters > 0 && (isLaps(eventType) ? read.meters >= run.meters : read.result.finish === true)));
        const output = [];
        for (const item of items) {
            const place = placeAt(course, item.along);
            const shared = output.find(marker => metersBetween(marker.place, place) < SAME_PLACE);
            if (undefined !== shared) {
                shared.items.push(item);
            }
            else {
                output.push({ place, label: '', items: [item] });
            }
        }
        for (const marker of output) {
            // the finish of a race of laps is there however many laps have been run
            marker.label = shortNames(marker.items.map(item => isLaps(eventType) && item.meters >= run.meters ? 'Finish' : item.name)
                .filter((name, index, all) => all.indexOf(name) === index)).replace('Start, Finish', 'Start/Finish');
        }
        return output;
    }

    // ---- The page -----------------------------------------------------------------------------------------------

    const card = document.getElementById('course');
    const SVG = 'http://www.w3.org/2000/svg';
    const RUNNER = [['circle', { cx: 15, cy: 4, r: 2.2 }], ['path', { d: 'M6.5 9.5 10 7l4 1.2-2.6 5 3.6 2.8v5M11.4 13.2 9.5 17H5.5M14 8.2l1.8 3 3 .6' }]];
    const CREDITS = [
        ['\u00a9 OpenFreeMap', 'https://openfreemap.org/'],
        ['\u00a9 OpenMapTiles', 'https://www.openmaptiles.org/'],
        ['Data from OpenStreetMap', 'https://www.openstreetmap.org/copyright'],
    ];

    const page = {
        data: null,
        // How far this device's clock is behind the app's.
        clock: 0,
        course: null,
        run: null,
        reads: [],
        markers: [],
        // The parts of the page that change without the rest of it being drawn again.
        parts: null,
        // The picture of the map that's shown, kept so it isn't loaded again each time the results change.
        picture: null,
        // The size of picture that's shown.
        map: null,
        // Which segment's times are open, by its label.
        opened: null,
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

    function drawing(tag, attributes) {
        const output = document.createElementNS(SVG, tag);
        for (const [name, value] of Object.entries(attributes)) {
            output.setAttribute(name, value);
        }
        return output;
    }

    const percent = (value, whole) => `${value / whole * 100}%`;
    const isMetric = () => page.unit === 'km' || page.unit === 'm';

    function distance(meters) {
        return `${(meters / unitMeters(page.unit)).toFixed(page.unit === 'mi' || page.unit === 'km' ? 2 : 0)} ${page.unit}`;
    }

    function height(meters) {
        return isMetric() ? `${Math.round(meters).toLocaleString()} m` : `${Math.round(meters / 0.3048).toLocaleString()} ft`;
    }

    function formatTime(result) {
        const pad = value => value < 10 ? `0${value}` : `${value}`;
        const hour = Math.floor(result.chip_seconds / 3600);
        const minutes = pad(Math.floor((result.chip_seconds % 3600) / 60));
        const rest = `${minutes}:${pad(result.chip_seconds % 60)}.${Math.floor(result.chip_milliseconds / 100)}`;
        return hour > 0 ? `${hour}:${rest}` : rest;
    }

    /** Where a place is on the picture, as how far across and down it is from 0 to 1. */
    function onMap(spot) {
        const map = page.map;
        const latitude = spot[1] * Math.PI / 180;
        const x = (spot[0] + 180) / 360;
        const y = (1 - Math.log(Math.tan(latitude) + 1 / Math.cos(latitude)) / Math.PI) / 2;
        return { x: (x - map.left) / (map.right - map.left), y: (y - map.top) / (map.bottom - map.top) };
    }

    function putOnMap(item, spot) {
        const { x, y } = onMap(spot);
        item.style.left = percent(x, 1);
        item.style.top = percent(y, 1);
    }

    /** Reads what the server sent, which has the course, the runner's results, and what the picture of the map covers. */
    function use(data) {
        page.data = data;
        page.clock = data.now - Date.now();
        // distances without a length only have the finish's
        const finish = data.segments.find(seg => seg.name.trim() === 'Finish');
        const known = data.length > 0 && unitMeters(data.unit) > 0;
        page.unit = known ? data.unit : finish && unitMeters(finish.distance_unit) > 0 ? finish.distance_unit : 'mi';
        const official = (known ? data.length : finish ? finish.distance_value : 0) * unitMeters(page.unit);
        page.course = readCourse(data);
        page.run = runCourse(page.course, official, isLaps(data.type));
        page.reads = readsOf(data.results, data.segments, page.run, data.type);
        page.markers = markersOf(page.course, page.run, data.segments, page.reads, data.type);
    }

    function estimate() {
        // someone marked finished in a race of laps isn't out on the course, which only their distance's laps would say
        if (page.data.done === true) {
            return null;
        }
        return estimatePosition(page.data.results, page.reads, page.data.segments, page.run, page.data.type, Date.now() + page.clock);
    }

    // ---- The map ------------------------------------------------------------------------------------------------

    /** Loads the picture of the map. Until then, or without one, the course is on a plain background. */
    function mapPicture() {
        if (page.picture !== null && page.picture.dataset.url === page.map.url) {
            return page.picture;
        }
        const output = element('img', 'course-picture');
        output.dataset.url = page.map.url;
        output.alt = '';
        output.addEventListener('load', () => {
            output.style.visibility = 'visible';
        });
        output.addEventListener('error', () => {
            output.style.visibility = 'hidden';
            setTimeout(() => {
                if (page.picture === output) {
                    output.src = `${page.map.url}&${Date.now()}`;
                }
            }, MAP_RETRY);
        });
        output.src = page.map.url;
        page.picture = output;
        return output;
    }

    /**
     * Moves a line to the right of the way it's run, so the two ways of an out and back are side by side.
     * @param spots Where it goes on the picture, in pixels.
     */
    function offsetLine(spots, by) {
        const path = spots.filter((spot, i) => i === 0 || Math.hypot(spot.x - spots[i - 1].x, spot.y - spots[i - 1].y) > 0.01);
        return path.map((spot, i) => {
            const before = path[Math.max(0, i - 1)];
            const after = path[Math.min(path.length - 1, i + 1)];
            const length = Math.hypot(after.x - before.x, after.y - before.y) || 1;
            return { x: spot.x - (after.y - before.y) / length * by, y: spot.y + (after.x - before.x) / length * by };
        });
    }

    function drawLine(spots, className) {
        const places = spots.map(onMap).map(({ x, y }) => ({ x: x * page.map.width, y: y * page.map.height }));
        // the picture is made bigger or smaller to fit the page
        const scale = page.map.width / (card.clientWidth || page.map.width);
        const points = offsetLine(places, LINE_OFFSET * scale).map(({ x, y }) => `${x.toFixed(1)},${y.toFixed(1)}`).join(' ');
        return drawing('polyline', { points, class: className, 'vector-effect': 'non-scaling-stroke' });
    }

    /** What's at a marker, a line for each thing there. */
    function describeMarker(marker) {
        return marker.items.map(item => [
            item.name,
            item.meters > 0 ? distance(item.meters) : '',
            item.result === null ? '' : formatTime(item.result),
        ].filter(x => x.length > 0).join(' - '));
    }

    function drawMap() {
        const { course, markers } = page;
        const output = element('div', 'course-map');
        output.setAttribute('role', 'region');
        output.setAttribute('aria-label', 'Course map');
        output.style.aspectRatio = `${page.map.width} / ${page.map.height}`;
        output.appendChild(mapPicture());

        const lines = drawing('svg', { viewBox: `0 0 ${page.map.width} ${page.map.height}`, preserveAspectRatio: 'none', class: 'course-lines', 'aria-hidden': 'true' });
        const loops = loopParts(course).map(part => lineBetween(course, part.from, part.to));
        lines.appendChild(drawLine(course.line, 'course-line-edge'));
        lines.appendChild(drawLine(course.line, 'course-line'));
        for (const loop of loops) {
            lines.appendChild(drawLine(loop, 'course-line-edge'));
            lines.appendChild(drawLine(loop, 'course-line course-line-loop'));
        }
        page.parts.lines = lines;
        page.parts.done = null;
        output.appendChild(lines);

        const labels = [];
        const pins = [];
        for (const marker of markers) {
            const described = describeMarker(marker);
            const pin = element('button', 'course-pin');
            pin.type = 'button';
            pin.setAttribute('aria-label', described.join(', '));
            pin.addEventListener('click', event => {
                event.stopPropagation();
                page.opened = page.opened === marker.label ? null : marker.label;
                showPopup();
            });
            putOnMap(pin, marker.place);
            output.appendChild(pin);
            pins.push(pin);
            const label = element('span', 'course-label', marker.label);
            putOnMap(label, marker.place);
            output.appendChild(label);
            labels.push(label);
        }

        const credits = element('div', 'course-credits');
        for (const [name, address] of CREDITS) {
            const link = element('a', '', name);
            link.href = address;
            link.target = '_blank';
            link.rel = 'noreferrer';
            credits.appendChild(link);
        }
        output.appendChild(credits);
        page.parts.map = output;
        page.parts.labels = labels;
        page.parts.pins = pins;
        return output;
    }

    /** Puts each name beside its pin where it doesn't run into another one, or leaves it out if there isn't anywhere. */
    function placeLabels() {
        const box = page.parts.map.getBoundingClientRect();
        const touches = (a, b) => a.left < b.right + LABEL_GAP && a.right > b.left - LABEL_GAP && a.top < b.bottom + LABEL_GAP && a.bottom > b.top - LABEL_GAP;
        const taken = [];
        for (const label of page.parts.labels) {
            const free = ['top', 'right', 'left', 'bottom'].some(side => {
                label.dataset.side = side;
                const spot = label.getBoundingClientRect();
                const inside = spot.left >= box.left && spot.right <= box.right && spot.top >= box.top && spot.bottom <= box.bottom;
                if (!inside || taken.some(other => touches(spot, other))) {
                    return false;
                }
                taken.push(spot);
                return true;
            });
            label.style.visibility = free ? 'visible' : 'hidden';
        }
    }

    /** Shows the times at the segment that was picked. */
    function showPopup() {
        if (page.parts.popup) {
            page.parts.popup.remove();
            page.parts.popup = null;
        }
        const marker = page.markers.find(x => x.label === page.opened);
        if (!marker) {
            return;
        }
        const { x, y } = onMap(marker.place);
        const popup = element('div', `course-popup ${y > 0.5 ? 'course-popup-above' : ''}`);
        for (const line of describeMarker(marker)) {
            popup.appendChild(element('div', '', line));
        }
        popup.addEventListener('click', event => event.stopPropagation());
        putOnMap(popup, marker.place);
        page.parts.map.appendChild(popup);
        page.parts.popup = popup;
        // kept on the map when the segment is near its side
        const width = page.parts.map.getBoundingClientRect().width;
        const half = popup.getBoundingClientRect().width / 2 + 4;
        popup.style.left = `${Math.max(half, Math.min(width - half, x * width))}px`;
    }

    /** Shows the spot on the map that's being pointed at on the elevation. */
    function pointOnMap(along) {
        if (page.parts.pointed) {
            page.parts.pointed.remove();
            page.parts.pointed = null;
        }
        if (along !== null) {
            page.parts.pointed = element('span', 'course-pointed');
            putOnMap(page.parts.pointed, placeAt(page.course, along));
            page.parts.map.appendChild(page.parts.pointed);
        }
    }

    // ---- The runner ---------------------------------------------------------------------------------------------

    function drawRunner() {
        const output = element('span', 'course-runner');
        output.setAttribute('role', 'img');
        output.setAttribute('aria-label', 'Estimated position');
        const icon = drawing('svg', { viewBox: '0 0 24 24', 'aria-hidden': 'true' });
        for (const [tag, attributes] of RUNNER) {
            icon.appendChild(drawing(tag, attributes));
        }
        output.appendChild(icon);
        return output;
    }

    function describeRunner(where) {
        const last = page.reads[page.reads.length - 1];
        const seen = readTime(last.result.local_time);
        const output = element('div', 'text-center mt-3');
        const line = element('div', 'h5 mb-1');
        line.appendChild(element('span', '', `${last.result.anonymous === true ? 'Runner' : last.result.first} is about `));
        const about = element('span', 'course-estimate', `${distance(where.meters)}*`);
        about.tabIndex = 0;
        about.setAttribute('aria-describedby', 'course-estimate-tip');
        const tip = element('span', 'course-estimate-tip', `Estimate based on ${last.result.segment}${seen === null ? '' : ` at ${new Date(seen).toLocaleTimeString()}`}`);
        tip.id = 'course-estimate-tip';
        tip.setAttribute('role', 'tooltip');
        about.appendChild(tip);
        line.appendChild(about);
        const lap = isLaps(page.data.type) ? `, on ${page.data.type === 'time' ? 'lap' : 'hour'} ${where.lap}`
            : where.laps > 1 ? `, on loop ${where.lap} of ${where.laps}` : '';
        line.appendChild(element('span', '', ` in${lap}`));
        output.appendChild(line);
        if (where.due) {
            output.appendChild(element('div', 'text-secondary', 'They should be at the next timing point any time now.'));
        }
        return output;
    }

    /** Colors the part of the course they've been on, and the timing points on it. */
    function drawDone(where) {
        const parts = page.parts;
        if (parts.done) {
            parts.done.remove();
            parts.done = null;
        }
        const along = doneAlong(page.run, page.reads, where);
        if (along > 0) {
            parts.done = drawLine(lineBetween(page.course, 0, along), 'course-line course-line-done');
            parts.lines.appendChild(parts.done);
        }
        page.markers.forEach((marker, i) => {
            parts.pins[i].className = `course-pin${isPassed(marker, along) ? ' course-pin-passed' : ''}`;
        });
        if (parts.chart) {
            const meters = doneMeters(page.reads, where);
            parts.chartAhead.style.clipPath = `inset(0 0 0 ${percent(meters, page.run.meters)})`;
            parts.chartDone.style.clipPath = `inset(0 ${percent(page.run.meters - meters, page.run.meters)} 0 0)`;
        }
    }

    /** Moves the runner to where they might be by now. */
    function moveRunner() {
        const parts = page.parts;
        const where = estimate();
        drawDone(where);
        if (where === null) {
            for (const name of ['runner', 'chartRunner']) {
                if (parts[name]) {
                    parts[name].remove();
                    parts[name] = null;
                }
            }
            parts.about.replaceChildren();
            parts.said = '';
            return;
        }
        if (!parts.runner) {
            parts.runner = drawRunner();
            parts.map.appendChild(parts.runner);
        }
        putOnMap(parts.runner, placeAt(page.course, where.along));
        if (parts.chart) {
            if (!parts.chartRunner) {
                parts.chartRunner = element('span', 'course-chart-dot course-chart-runner');
                parts.chart.appendChild(parts.chartRunner);
            }
            parts.chartRunner.style.left = percent(where.meters, page.run.meters);
            parts.chartRunner.style.top = chartTop(where.along);
        }
        // Only when it says something else, so what it's based on stays open while it's pointed at.
        const said = `${distance(where.meters)} ${where.lap} ${where.due}`;
        if (parts.said !== said) {
            parts.said = said;
            const focused = document.activeElement && document.activeElement.className === 'course-estimate';
            const about = describeRunner(where);
            parts.about.replaceChildren(about);
            if (focused) {
                parts.about.querySelector('.course-estimate').focus({ preventScroll: true });
            }
        }
    }

    // ---- The elevation ------------------------------------------------------------------------------------------

    // A flat course isn't stretched to look like it has mountains.
    const LEAST_RANGE = 30;
    const CHART_WIDTH = 1000;
    const CHART_HEIGHT = 100;
    // How far each press of an arrow key goes.
    const KEY_STEP = 0.02;
    // Spots closer together than this look the same.
    const LEAST_WIDTH = 0.5;

    function chartY(along) {
        const heights = page.course.heights;
        const lowest = Math.min(...heights);
        const high = Math.max(...heights);
        const range = Math.max(LEAST_RANGE, high - lowest);
        const low = lowest - (range - (high - lowest)) / 2;
        return CHART_HEIGHT - 2 - (heightAt(page.course, along) - low) / range * (CHART_HEIGHT - 6);
    }

    const chartTop = along => percent(chartY(along), CHART_HEIGHT);

    /** Draws how high the course is as it's run, with every time through each loop. */
    function drawChartLines(className) {
        const { course, run } = page;
        const output = drawing('svg', { class: className, viewBox: `0 0 ${CHART_WIDTH} ${CHART_HEIGHT}`, preserveAspectRatio: 'none', 'aria-hidden': 'true' });
        const x = meters => meters / run.meters * CHART_WIDTH;
        const step = course.length / (course.heights.length - 1);
        run.legs.forEach((leg, index) => {
            const spots = [`${x(leg.start).toFixed(1)},${chartY(leg.from).toFixed(1)}`];
            let last = x(leg.start);
            for (let i = Math.floor(leg.from / step) + 1; i * step < leg.to; i++) {
                const next = x(leg.start + (leg.end - leg.start) * (i * step - leg.from) / (leg.to - leg.from));
                if (next - last >= LEAST_WIDTH) {
                    spots.push(`${next.toFixed(1)},${chartY(i * step).toFixed(1)}`);
                    last = next;
                }
            }
            spots.push(`${x(leg.end).toFixed(1)},${chartY(leg.to).toFixed(1)}`);
            const path = spots.join(' L');
            const part = drawing('g', { class: leg.lap > 0 ? 'course-chart-loop' : 'course-chart-course' });
            part.appendChild(drawing('path', { class: 'course-chart-area', d: `M${path} L${x(leg.end)},${CHART_HEIGHT} L${x(leg.start)},${CHART_HEIGHT} Z` }));
            part.appendChild(drawing('path', { class: 'course-chart-line', d: `M${path}`, 'vector-effect': 'non-scaling-stroke' }));
            if (index > 0 && leg.lap > 1 && leg.lap !== run.legs[index - 1].lap) {
                part.appendChild(drawing('path', { class: 'course-chart-again', d: `M${x(leg.start)},${CHART_HEIGHT} L${x(leg.start)},${chartY(leg.from)}`, 'vector-effect': 'non-scaling-stroke' }));
            }
            output.appendChild(part);
        });
        return output;
    }

    function drawChart() {
        const { course, run } = page;
        const describe = meters => `${distance(meters)}, ${height(heightAt(course, spotAt(run, meters).along))}`;
        const output = element('div', 'd-flex');
        const axis = element('div', 'course-chart-axis text-secondary');
        axis.appendChild(element('span', '', height(Math.max(...course.heights))));
        axis.appendChild(element('span', '', height(Math.min(...course.heights))));
        output.appendChild(axis);

        const chart = element('div', 'course-chart');
        chart.tabIndex = 0;
        chart.setAttribute('role', 'slider');
        chart.setAttribute('aria-label', 'Elevation along the course');
        chart.setAttribute('aria-valuemin', 0);
        chart.setAttribute('aria-valuemax', Math.round(run.meters));
        // Drawn twice, with what they've done showing from one and the rest from the other.
        page.parts.chartAhead = drawChartLines('');
        page.parts.chartDone = drawChartLines('course-chart-done');
        chart.appendChild(page.parts.chartAhead);
        chart.appendChild(page.parts.chartDone);
        output.appendChild(chart);
        page.parts.chart = chart;

        let pointed = null;
        let shown = [];
        const point = meters => {
            pointed = meters;
            shown.forEach(item => item.remove());
            shown = [];
            chart.setAttribute('aria-valuenow', Math.round(meters || 0));
            chart.setAttribute('aria-valuetext', describe(meters || 0));
            if (meters === null) {
                pointOnMap(null);
                return;
            }
            const along = spotAt(run, meters).along;
            const dot = element('span', 'course-chart-dot');
            dot.style.top = chartTop(along);
            shown = [
                element('span', 'course-chart-cross'),
                dot,
                element('span', `course-chart-tip${meters > run.meters / 2 ? ' course-chart-tip-left' : ''}`, describe(meters)),
            ];
            for (const item of shown) {
                item.style.left = percent(meters, run.meters);
                chart.appendChild(item);
            }
            pointOnMap(along);
        };
        const move = event => {
            const box = chart.getBoundingClientRect();
            if (box.width > 0) {
                point(Math.min(1, Math.max(0, (event.clientX - box.left) / box.width)) * run.meters);
            }
        };
        chart.addEventListener('pointermove', move);
        chart.addEventListener('pointerdown', move);
        chart.addEventListener('pointerleave', () => point(null));
        chart.addEventListener('blur', () => point(null));
        chart.addEventListener('keydown', event => {
            const step = event.key === 'ArrowRight' ? KEY_STEP : event.key === 'ArrowLeft' ? -KEY_STEP : 0;
            if (step !== 0) {
                event.preventDefault();
                point(Math.min(run.meters, Math.max(0, (pointed || 0) + step * run.meters)));
            }
        });
        point(null);
        return output;
    }

    function drawElevation() {
        const climbed = climb(page.course, page.run);
        const output = element('div', 'mt-3');
        const title = element('div', 'd-flex flex-wrap justify-content-between align-items-baseline mb-1');
        title.appendChild(element('span', 'h5 m-0', 'Elevation'));
        title.appendChild(element('span', '', `${height(climbed.up)} up, ${height(climbed.down)} down${isLaps(page.data.type) ? ' each lap' : ''}`));
        output.appendChild(title);
        output.appendChild(drawChart());
        const credit = element('div', 'text-end small');
        const link = element('a', 'text-secondary', 'Elevation: Terrain Tiles');
        link.href = 'https://github.com/tilezen/joerd/blob/master/docs/attribution.md';
        link.target = '_blank';
        link.rel = 'noreferrer';
        credit.appendChild(link);
        output.appendChild(credit);
        return output;
    }

    // ---- Keeping it current -------------------------------------------------------------------------------------

    function pickMap() {
        const width = card.getBoundingClientRect().width;
        return page.data.maps[width > 0 && width < NARROW ? 1 : 0];
    }

    function render() {
        page.map = pickMap();
        page.parts = {};
        const box = element('div', 'container-lg lg-max-width m-4 mx-auto shadow p-4');
        box.appendChild(element('div', 'h2 text-center text-important', 'Course'));
        box.appendChild(drawMap());
        page.parts.about = element('div');
        box.appendChild(page.parts.about);
        if (page.course.heights !== null) {
            box.appendChild(drawElevation());
        }
        card.replaceChildren(box);
        placeLabels();
        showPopup();
        moveRunner();
    }

    /** Gets the runner's times again, for the rest of the page. */
    async function refreshTimes() {
        const response = await fetch(window.location.href, { cache: 'no-store' });
        if (response.ok) {
            const fetched = new DOMParser().parseFromString(await response.text(), 'text/html');
            for (const id of ['runner', 'times']) {
                const changed = fetched.getElementById(id);
                if (changed !== null) {
                    document.getElementById(id).replaceChildren(...changed.children);
                }
            }
        }
    }

    async function refresh() {
        try {
            const response = await fetch(`/course/data/${encodeURIComponent(card.dataset.bib)}`, { cache: 'no-store' });
            if (response.ok) {
                const again = page.data !== null;
                use(await response.json());
                render();
                if (again) {
                    await refreshTimes();
                }
            } else if (response.status === 404) {
                // Their distance doesn't have a course anymore.
                page.data = null;
                card.replaceChildren();
                await refreshTimes();
            }
        } catch (error) {
            // What's on the page stays there until the app can be reached again.
            console.warn('Unable to get the course.', error);
        }
    }

    /**
     * Fetches the results again whenever they change, the same way the results page does.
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
        let watchdog = null;
        const connect = again => {
            const source = new EventSource('/results/stream');
            let connectedBefore = again;
            const heard = () => {
                clearTimeout(watchdog);
                watchdog = setTimeout(() => {
                    source.close();
                    connect(true);
                }, LIVE_STREAM_TIMEOUT);
            };
            source.addEventListener('ready', () => {
                heard();
                // a second ready means the stream reconnected and may have missed a change
                if (connectedBefore) {
                    refresh();
                }
                connectedBefore = true;
            });
            source.addEventListener('results', () => {
                heard();
                refresh();
            });
            source.addEventListener('ping', heard);
            source.onerror = () => {
                // the browser retries dropped streams by itself; a closed one won't come back
                if (source.readyState === EventSource.CLOSED) {
                    clearTimeout(watchdog);
                    startPolling();
                }
            };
            heard();
        };
        connect(false);
    }

    // ---- Start --------------------------------------------------------------------------------------------------

    document.addEventListener('click', () => {
        if (page.opened !== null) {
            page.opened = null;
            showPopup();
        }
    });
    window.addEventListener('resize', () => {
        if (page.data === null) {
            return;
        }
        if (pickMap() !== page.map) {
            render();
        } else {
            placeLabels();
            showPopup();
        }
    });
    setInterval(() => {
        if (page.data !== null) {
            moveRunner();
        }
    }, MOVE_INTERVAL);
    refresh();
    watchForChanges();
}());
