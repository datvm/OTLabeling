const directoryName = "ot-labeling";
const databaseName = "labeling.sqlite";
const manifestName = "manifest.json";

export async function beforeStart() {
    const database = await startWorker();

    globalThis.appDb = {
        query(sql, params) {
            return database.query(sql, params);
        },

        queryTable(sql) {
            return database.queryTable(sql);
        },

        async copyText(text) {
            const value = String(text ?? "");
            try {
                await navigator.clipboard.writeText(value);
                return;
            } catch {
            }

            const area = document.createElement("textarea");
            area.value = value;
            area.setAttribute("readonly", "");
            area.style.position = "fixed";
            area.style.left = "-9999px";
            document.body.appendChild(area);
            area.select();
            const copied = document.execCommand("copy");
            area.remove();
            if (!copied)
                throw new Error("Could not copy the note.");
        },

        async openLocal() {
            const directory = await catalogDirectory();
            const manifestFile = await tryFile(directory, manifestName);
            const databaseFile = await tryFile(directory, databaseName);
            if (!manifestFile && !databaseFile)
                return null;
            if (!manifestFile || !databaseFile)
                throw new Error("The stored database is incomplete. Remove it and download again.");

            const manifest = JSON.parse(await manifestFile.text());
            const bytes = new Uint8Array(await databaseFile.arrayBuffer());
            await database.open(bytes);
            return manifest;
        },

        async download(url, manifest, progress) {
            if (!manifest)
                throw new Error("The catalog manifest is missing.");

            const response = await fetch(url, { cache: "no-store" });
            if (!response.ok)
                throw new Error("Could not download the database (" + response.status + ").");
            if (!response.body)
                throw new Error("The database download has no body.");

            const headerLength = Number(response.headers.get("content-length"));
            const expected = headerLength > 0 ? headerLength : 0;
            const downloaded = await readAll(response.body, progress, expected);
            const bytes = await sqliteBytes(downloaded, manifest);

            const directory = await catalogDirectory();
            await writeFile(directory, databaseName, bytes);
            await writeFile(directory, manifestName, new TextEncoder().encode(JSON.stringify(manifest)));
            await database.open(bytes);
            return manifest;
        },

        async remove() {
            await database.close();

            const directory = await catalogDirectory();
            await removeFile(directory, databaseName);
            await removeFile(directory, manifestName);
        }
    };
}

function startWorker() {
    const worker = new Worker(new URL("db-worker.js", document.baseURI), { type: "module" });
    const pending = new Map();
    let nextId = 0;
    let ready;

    const readyPromise = new Promise((resolve, reject) => {
        ready = { resolve, reject };
    });

    function call(op, fields, transfer) {
        const id = ++nextId;
        return new Promise((resolve, reject) => {
            pending.set(id, { resolve, reject });
            try {
                const message = { id, op };
                if (fields)
                    Object.assign(message, fields);
                worker.postMessage(message, transfer || []);
            } catch (error) {
                pending.delete(id);
                reject(error);
            }
        });
    }

    const api = {
        query(sql, params) {
            const list = params && typeof params.length === "number" ? Array.from(params) : [];
            return call("query", { sql, params: list });
        },

        queryTable(sql) {
            return call("queryTable", { sql });
        },

        open(bytes) {
            return call("open", { buffer: bytes.buffer }, [bytes.buffer]);
        },

        close() {
            return call("close");
        }
    };

    worker.onmessage = (event) => {
        const message = event.data;
        if (!message)
            return;

        if (message.op === "ready") {
            ready.resolve(api);
            return;
        }

        if (message.op === "failed") {
            ready.reject(new Error(message.error || "The database worker failed."));
            return;
        }

        const waiter = pending.get(message.id);
        if (!waiter)
            return;

        pending.delete(message.id);
        if (message.ok)
            waiter.resolve(message.result);
        else
            waiter.reject(new Error(message.error || "The database request failed."));
    };

    worker.onerror = (event) => {
        const error = new Error(event.message || "The database worker failed.");
        ready.reject(error);
        for (const waiter of pending.values())
            waiter.reject(error);
        pending.clear();
    };

    return readyPromise;
}

async function readAll(stream, progress, expected) {
    const reader = stream.getReader();
    const chunks = [];
    let received = 0;
    let reportedAt = 0;
    const total = expected > 0 ? expected : 0;
    while (true) {
        const step = await reader.read();
        if (step.done)
            break;

        chunks.push(step.value);
        received += step.value.length;
        const now = performance.now();
        if (progress && (received === total || now - reportedAt >= 100)) {
            reportedAt = now;
            await progress.invokeMethodAsync("Report", received, total);
        }
    }

    if (progress)
        await progress.invokeMethodAsync("Report", received, total);

    const bytes = new Uint8Array(received);
    let offset = 0;
    for (const chunk of chunks) {
        bytes.set(chunk, offset);
        offset += chunk.length;
    }
    return bytes;
}

async function sqliteBytes(downloaded, manifest) {
    const encoding = String(manifest.encoding || "").trim().toLowerCase();
    if (!encoding) {
        if (manifest.sha256)
            await requireHash(downloaded, manifest.sha256, "The database");
        return downloaded;
    }
    if (encoding !== "gzip")
        throw new Error("The catalog compression is not supported.");

    const sqlite = await expandGzip(downloaded, manifest);
    if (!isSqlite(sqlite))
        throw new Error("The database is not a SQLite file.");
    if (Number(manifest.bytes) > 0 && sqlite.length !== Number(manifest.bytes))
        throw new Error("The database size does not match the catalog.");
    await requireHash(sqlite, manifest.sha256, "The database");
    return sqlite;
}

async function expandGzip(downloaded, manifest) {
    const expected = String(manifest.compressedSha256 || "").trim();
    if (!expected)
        throw new Error("The catalog is missing the compressed database hash.");

    const actual = await sha256Hex(downloaded);
    if (actual === expected.toLowerCase())
        return await gunzip(downloaded);

    // fetch removes Content-Encoding, so a host that gzips the response yields the sqlite bytes.
    if (isSqlite(downloaded))
        return downloaded;

    throw new Error("The compressed database does not match the catalog.");
}

async function gunzip(bytes) {
    if (typeof DecompressionStream !== "function")
        throw new Error("This browser cannot expand the database.");

    try {
        const stream = new Blob([bytes]).stream().pipeThrough(new DecompressionStream("gzip"));
        return await readAll(stream);
    } catch (error) {
        throw new Error("The database could not be expanded.");
    }
}

function isSqlite(bytes) {
    const mark = "SQLite format 3";
    if (!bytes || bytes.length < 16)
        return false;
    for (let index = 0; index < mark.length; index++) {
        if (bytes[index] !== mark.charCodeAt(index))
            return false;
    }
    return bytes[15] === 0;
}

async function requireHash(bytes, expected, label) {
    const hash = String(expected || "").trim();
    if (!hash)
        throw new Error(label + " has no catalog hash.");

    const actual = await sha256Hex(bytes);
    if (actual !== hash.toLowerCase())
        throw new Error(label + " does not match the catalog.");
}

async function sha256Hex(bytes) {
    if (!globalThis.crypto || !crypto.subtle)
        throw new Error("This browser cannot check the database.");

    const digest = await crypto.subtle.digest("SHA-256", bytes);
    const view = new Uint8Array(digest);
    let hex = "";
    for (let index = 0; index < view.length; index++)
        hex += view[index].toString(16).padStart(2, "0");
    return hex;
}

async function catalogDirectory() {
    if (!navigator.storage || !navigator.storage.getDirectory)
        throw new Error("This browser cannot store the database.");

    const root = await navigator.storage.getDirectory();
    return await root.getDirectoryHandle(directoryName, { create: true });
}

async function tryFile(directory, name) {
    try {
        const handle = await directory.getFileHandle(name);
        return await handle.getFile();
    } catch (error) {
        if (error && error.name === "NotFoundError")
            return null;

        throw error;
    }
}

async function writeFile(directory, name, data) {
    const handle = await directory.getFileHandle(name, { create: true });
    const writable = await handle.createWritable();
    try {
        await writable.write(data);
    } finally {
        await writable.close();
    }
}

async function removeFile(directory, name) {
    try {
        await directory.removeEntry(name);
    } catch (error) {
        if (!error || error.name !== "NotFoundError")
            throw error;
    }
}

const analyzeCharts = new Map();

function chartConstructor() {
    const chart = globalThis.Chart;
    if (!chart)
        throw new Error("Chart.js is not loaded.");
    return chart;
}

function percentText(value) {
    const number = Number(value);
    if (!Number.isFinite(number))
        return "0.0%";
    return number.toFixed(1) + "%";
}

function wholeText(value) {
    const number = Number(value);
    if (!Number.isFinite(number))
        return "0";
    return String(Math.trunc(number));
}

function parsedValue(item) {
    const parsed = item.parsed;
    if (typeof parsed === "number")
        return parsed;
    return item.chart.options.indexAxis === "y" ? parsed.x : parsed.y;
}

function slicePercent(matched, total) {
    if (!Number.isFinite(matched) || !Number.isFinite(total) || total <= 0)
        return 0;
    return matched * 100 / total;
}

function tooltipLine(item) {
    const matchedList = item.dataset.matched || [];
    const totalList = item.dataset.totals || [];
    const placeList = item.dataset.places || [];
    const matched = Number(matchedList[item.dataIndex]);
    const total = Number(totalList[item.dataIndex]);
    const place = placeList[item.dataIndex] || "";
    const percent = slicePercent(matched, total);
    return wholeText(matched) + " matched / " + wholeText(total) + " total in " + place + " (" + percentText(percent) + ")";
}

function bookTooltipLines(item, resultTotal, otMatched, ntMatched) {
    const matchedList = item.dataset.matched || [];
    const totalList = item.dataset.totals || [];
    const testamentList = item.dataset.testaments || [];
    const matched = Number(matchedList[item.dataIndex]);
    const bookTotal = Number(totalList[item.dataIndex]);
    const testament = String(testamentList[item.dataIndex] || "").trim().toUpperCase();
    const lines = [
        wholeText(matched) + " matched",
        percentText(slicePercent(matched, resultTotal)) + " of result",
        percentText(slicePercent(matched, bookTotal)) + " of book",
    ];
    if (testament === "OT")
        lines.push(percentText(slicePercent(matched, otMatched)) + " of OT");
    else if (testament === "NT")
        lines.push(percentText(slicePercent(matched, ntMatched)) + " of NT");
    return lines;
}

function pieTooltipLine(item) {
    const matchedList = item.dataset.matched || [];
    const totalList = item.dataset.totals || [];
    const placeList = item.dataset.places || [];
    const matched = Number(matchedList[item.dataIndex]);
    const total = Number(totalList[item.dataIndex]);
    const place = placeList[item.dataIndex] || "";
    return place + ": " + wholeText(matched) + " (" + percentText(slicePercent(matched, total)) + ")";
}

const bookLandmarks = new Set(["genesis", "psalms", "psalm", "matthew", "revelation"]);

function isLandmarkLabel(label) {
    return bookLandmarks.has(String(label || "").trim().toLowerCase());
}

function keepCategoryTick(labels, index) {
    if (index === 0 || index === labels.length - 1)
        return true;
    return isLandmarkLabel(labels[index]);
}

function chartBarValues(chart) {
    const datasets = chart.data.datasets || [];
    for (let index = 0; index < datasets.length; index++) {
        const dataset = datasets[index];
        if (dataset.yAxisID === "y1" || dataset.type === "line")
            continue;
        return dataset.data || [];
    }
    return [];
}

function peakIndexes(values) {
    let max = -Infinity;
    for (let index = 0; index < values.length; index++) {
        const value = Number(values[index]);
        if (Number.isFinite(value) && value > max)
            max = value;
    }
    if (!Number.isFinite(max) || max <= 0)
        return [];

    const peaks = [];
    const epsilon = 1e-9 * Math.max(1, Math.abs(max));
    for (let index = 0; index < values.length; index++) {
        const value = Number(values[index]);
        if (Number.isFinite(value) && Math.abs(value - max) <= epsilon)
            peaks.push(index);
    }
    return peaks;
}

function labelTextWidth(ctx, font, text) {
    ctx.save();
    if (font && font.string)
        ctx.font = font.string;
    const width = ctx.measureText(String(text || "")).width;
    ctx.restore();
    return width;
}

function alignedRange(x, width, align, pad) {
    let left;
    if (align === "left" || align === "start")
        left = x;
    else if (align === "right" || align === "end")
        left = x - width;
    else
        left = x - width / 2;
    return { left: left - pad, right: left + width + pad };
}

function rangesOverlap(a, b) {
    return a.left < b.right && b.left < a.right;
}

function overlapsAny(range, occupied) {
    for (let index = 0; index < occupied.length; index++) {
        if (rangesOverlap(range, occupied[index]))
            return true;
    }
    return false;
}

function peakLabelItems(scale) {
    if (scale && typeof scale.getLabelItems === "function")
        return scale.getLabelItems() || [];
    return [];
}

function occupiedTickRanges(scale, ctx, font, pad) {
    const occupied = [];
    const items = peakLabelItems(scale);
    if (items.length > 0) {
        for (let index = 0; index < items.length; index++) {
            const item = items[index];
            const text = Array.isArray(item.label) ? item.label.join(" ") : String(item.label || "");
            const width = labelTextWidth(ctx, item.font || font, text);
            const x = item.options && item.options.translation ? item.options.translation[0] : 0;
            const align = item.options && item.options.textAlign ? item.options.textAlign : "center";
            occupied.push(alignedRange(x, width, align, pad));
        }
        return occupied;
    }

    const names = scale.chart.data.labels || [];
    const ticks = scale.ticks || [];
    for (let index = 0; index < ticks.length; index++) {
        const tick = ticks[index];
        const text = tick.label || names[tick.value] || "";
        const width = labelTextWidth(ctx, font, text);
        const x = scale.getPixelForValue(tick.value);
        const align = index === 0 ? "left" : index === ticks.length - 1 ? "right" : "center";
        occupied.push(alignedRange(x, width, align, pad));
    }
    return occupied;
}

function placePeakLabel(scale, x0, width, occupied, pad) {
    const min = scale.left;
    const max = scale.right;
    const natural = alignedRange(x0, width, "center", pad);
    if (natural.left >= min && natural.right <= max && !overlapsAny(natural, occupied))
        return { x: x0, range: natural };

    const step = 2;
    const maxShift = Math.max(width * 1.5, 48);
    const limit = Math.min(Math.max(max - min, 0), maxShift);
    let best = null;
    let bestShift = Infinity;
    for (let dir = -1; dir <= 1; dir += 2) {
        for (let distance = step; distance <= limit; distance += step) {
            const x = x0 + dir * distance;
            const range = alignedRange(x, width, "center", pad);
            if (range.left < min || range.right > max)
                break;
            if (overlapsAny(range, occupied))
                continue;
            if (distance < bestShift) {
                best = { x, range };
                bestShift = distance;
            }
            break;
        }
    }
    return best;
}

function drawPeakBookLabels(chart) {
    const scale = chart.scales && chart.scales.x;
    if (!scale)
        return;

    const names = chart.data.labels || [];
    const peaks = peakIndexes(chartBarValues(chart));
    if (peaks.length === 0 || names.length === 0)
        return;

    const items = peakLabelItems(scale);
    const sample = items[0];
    const font = sample && sample.font ? sample.font : { string: "12px sans-serif" };
    const color = sample && sample.options && sample.options.color ? sample.options.color : "#666666";
    const baseline = sample && sample.options && sample.options.textBaseline ? sample.options.textBaseline : "top";
    const textOffset = sample && Number.isFinite(sample.textOffset) ? sample.textOffset : 0;
    const y = sample && sample.options && sample.options.translation ? sample.options.translation[1] + textOffset : (scale.bottom + 4);
    const pad = 6;
    const ctx = chart.ctx;
    const occupied = occupiedTickRanges(scale, ctx, font, pad);

    for (let index = 0; index < peaks.length; index++) {
        const peak = peaks[index];
        if (keepCategoryTick(names, peak))
            continue;

        const name = String(names[peak] || "");
        if (!name)
            continue;

        const width = labelTextWidth(ctx, font, name);
        const x0 = scale.getPixelForValue(peak);
        const placed = placePeakLabel(scale, x0, width, occupied, pad);
        if (!placed)
            continue;

        occupied.push(placed.range);
        ctx.save();
        ctx.font = font.string;
        ctx.fillStyle = color;
        ctx.textAlign = "center";
        ctx.textBaseline = baseline;
        ctx.fillText(name, placed.x, y);
        ctx.restore();
    }
}

function sharePercent(count, resultTotal) {
    if (!Number.isFinite(resultTotal) || resultTotal <= 0)
        return 0;
    return count * 100 / resultTotal;
}

function syncShareAxis(axis, resultTotal) {
    const y = axis.chart.scales.y;
    axis.min = 0;
    const yMax = y && Number.isFinite(y.max) ? y.max : 0;
    const max = sharePercent(yMax, resultTotal);
    axis.max = max > 0 ? max : 100;
}

function alignShareTicks(axis, resultTotal) {
    const y = axis.chart.scales.y;
    if (!y || !y.ticks || !Number.isFinite(resultTotal) || resultTotal <= 0)
        return;

    syncShareAxis(axis, resultTotal);
    axis.ticks = y.ticks.map(function (tick) {
        return { value: sharePercent(tick.value, resultTotal) };
    });
}

function placeTitle(items) {
    if (!items.length)
        return null;
    const item = items[0];
    const placeList = item.dataset.places || [];
    const place = placeList[item.dataIndex];
    if (place)
        return place;
    return item.label || null;
}

function destroyChart(id) {
    const chart = analyzeCharts.get(id);
    if (!chart)
        return;

    chart.destroy();
    analyzeCharts.delete(id);
}

function renderChart(id, spec) {
    destroyChart(id);
    const canvas = document.getElementById(id);
    if (!canvas || !spec || !spec.series || spec.series.length === 0)
        return;

    const Chart = chartConstructor();
    const isPie = spec.type === "pie";
    const horizontal = !!spec.horizontal;
    const stacked = !!spec.stacked;
    const dense = !!spec.dense;
    const countAxis = !!spec.countAxis;
    const shareAxis = !!spec.shareAxis && !horizontal;
    const bookTips = !!spec.bookTips;
    const resultTotal = Number(spec.resultTotal);
    const otMatched = Number(spec.otMatched);
    const ntMatched = Number(spec.ntMatched);
    const percentTicks = {
        callback(value) {
            return percentText(value);
        },
    };
    const countTicks = {
        precision: 0,
        callback(value) {
            return String(Math.round(Number(value)));
        },
    };
    const valueTicks = countAxis ? countTicks : percentTicks;
    const categoryTicks = horizontal
        ? { autoSkip: false }
        : dense
            ? { autoSkip: false, maxRotation: 0, minRotation: 0, align: "inner" }
            : { autoSkip: false, maxRotation: 45, minRotation: 0 };
    const categoryScale = {
        stacked: stacked,
        ticks: categoryTicks,
    };
    if (dense && !horizontal) {
        categoryScale.afterBuildTicks = function (axis) {
            const names = axis.chart.data.labels || [];
            if (names.length === 0)
                return;
            axis.ticks = axis.ticks.filter(function (tick) {
                return keepCategoryTick(names, tick.value);
            });
        };
    }

    const options = {
        responsive: true,
        maintainAspectRatio: false,
        plugins: {
            legend: {
                display: !!spec.legend,
                position: "bottom",
                labels: { boxWidth: 12, boxHeight: 12 },
            },
            tooltip: {
                displayColors: isPie,
                filter(item) {
                    if (item.dataset && item.dataset.yAxisID === "y1")
                        return false;
                    const raw = parsedValue(item);
                    return raw !== null && raw !== undefined && !Number.isNaN(raw);
                },
                callbacks: {
                    title(items) {
                        if (isPie || (!dense && !bookTips))
                            return null;
                        return placeTitle(items);
                    },
                    label(item) {
                        if (isPie)
                            return pieTooltipLine(item);
                        if (bookTips)
                            return bookTooltipLines(item, resultTotal, otMatched, ntMatched);
                        return tooltipLine(item);
                    },
                },
            },
        },
    };

    if (!isPie) {
        options.indexAxis = horizontal ? "y" : "x";
        options.interaction = {
            mode: "index",
            intersect: false,
            axis: horizontal ? "y" : "x",
        };
        options.scales = {
            x: horizontal
                ? { stacked: stacked, beginAtZero: true, ticks: valueTicks }
                : categoryScale,
            y: horizontal
                ? categoryScale
                : {
                    stacked: stacked,
                    beginAtZero: true,
                    position: "left",
                    ticks: valueTicks,
                },
        };
        if (shareAxis) {
            options.scales.y1 = {
                beginAtZero: true,
                position: "right",
                grid: { drawOnChartArea: false },
                ticks: percentTicks,
                afterDataLimits(axis) {
                    syncShareAxis(axis, resultTotal);
                },
                afterBuildTicks(axis) {
                    alignShareTicks(axis, resultTotal);
                },
            };
        }
    }

    const datasets = spec.series.map(function (series) {
        const dataset = {
            label: series.label,
            data: series.data,
            matched: series.matched || [],
            totals: series.totals || [],
            places: series.places || [],
            testaments: series.testaments || [],
            backgroundColor: series.colors,
            borderWidth: isPie ? 1 : 0,
            borderColor: isPie ? "#ffffff" : undefined,
            borderRadius: isPie ? 0 : dense ? 0 : 2,
            maxBarThickness: isPie || dense ? undefined : spec.maxBarThickness || 32,
            stack: !isPie && stacked ? "matches" : undefined,
            yAxisID: isPie || horizontal ? undefined : "y",
        };
        if (dense) {
            dataset.categoryPercentage = 1;
            dataset.barPercentage = 0.85;
        }
        return dataset;
    });
    if (shareAxis && spec.series.length > 0) {
        const series = spec.series[0];
        const matched = series.matched || [];
        const percents = [];
        for (let index = 0; index < matched.length; index++)
            percents.push(slicePercent(Number(matched[index]), resultTotal));
        datasets.push({
            type: "line",
            label: "",
            data: percents,
            yAxisID: "y1",
            showLine: false,
            pointRadius: 0,
            pointHoverRadius: 0,
            pointHitRadius: 0,
            borderWidth: 0,
            backgroundColor: "rgba(0,0,0,0)",
            borderColor: "rgba(0,0,0,0)",
        });
    }

    const plugins = [];
    if (dense && !horizontal && !isPie) {
        plugins.push({
            id: "analyzePeakBookLabels",
            afterDraw(chart) {
                drawPeakBookLabels(chart);
            },
        });
    }

    const chart = new Chart(canvas, {
        type: isPie ? "pie" : "bar",
        data: {
            labels: spec.labels || [],
            datasets,
        },
        options,
        plugins,
    });

    analyzeCharts.set(id, chart);
}

globalThis.analyzeCharts = {
    render: renderChart,
    destroy: destroyChart,
    destroyAll() {
        for (const id of Array.from(analyzeCharts.keys()))
            destroyChart(id);
    },
};

const analyzeVegaState = { result: null };

function destroyVega() {
    const current = analyzeVegaState.result;
    analyzeVegaState.result = null;
    if (!current)
        return;

    try {
        if (typeof current.finalize === "function")
            current.finalize();
        else if (current.view && typeof current.view.finalize === "function")
            current.view.finalize();
    } catch (error) {
    }
}

async function renderVega(id, specText) {
    destroyVega();
    const host = document.getElementById(id);
    if (!host)
        throw new Error("The chart area is not on the page.");
    if (typeof globalThis.vegaEmbed !== "function")
        throw new Error("Vega-Lite is not loaded.");

    const spec = typeof specText === "string" ? JSON.parse(specText) : specText;
    host.replaceChildren();
    try {
        const result = await globalThis.vegaEmbed(host, spec, {
            actions: false,
            renderer: "svg",
        });
        analyzeVegaState.result = result;
    } catch (error) {
        host.replaceChildren();
        throw error;
    }
}

function clipboardAllowsType(type) {
    if (typeof ClipboardItem !== "function")
        return false;

    const clipboard = navigator.clipboard;
    if (!clipboard || typeof clipboard.write !== "function")
        return false;
    if (typeof ClipboardItem.supports !== "function")
        return true;

    try {
        return ClipboardItem.supports(type);
    } catch (error) {
        return false;
    }
}

function blobFromCanvas(source) {
    const width = source.naturalWidth || source.width;
    const height = source.naturalHeight || source.height;
    if (!width || !height)
        return Promise.reject(new Error("The chart did not produce an image."));

    const canvas = document.createElement("canvas");
    canvas.width = width;
    canvas.height = height;
    const context = canvas.getContext("2d");
    if (!context)
        return Promise.reject(new Error("Could not draw the chart."));

    context.fillStyle = "#ffffff";
    context.fillRect(0, 0, width, height);
    context.drawImage(source, 0, 0);
    return new Promise((resolve, reject) => {
        canvas.toBlob((blob) => {
            if (blob)
                resolve(blob);
            else
                reject(new Error("Could not encode the chart as PNG."));
        }, "image/png");
    });
}

function loadImage(url) {
    return new Promise((resolve, reject) => {
        const image = new Image();
        image.onload = () => resolve(image);
        image.onerror = () => reject(new Error("Could not draw the chart."));
        image.src = url;
    });
}

async function pngFromSvg(svg) {
    const blob = new Blob([svg], { type: "image/svg+xml;charset=utf-8" });
    const url = URL.createObjectURL(blob);
    try {
        const image = await loadImage(url);
        return await blobFromCanvas(image);
    } finally {
        URL.revokeObjectURL(url);
    }
}

async function pngFromView(view) {
    if (typeof view.toCanvas === "function") {
        try {
            const canvas = await view.toCanvas(2);
            return await blobFromCanvas(canvas);
        } catch (error) {
        }
    }

    if (typeof view.toSVG !== "function")
        return null;

    const svg = String(await view.toSVG() ?? "");
    if (!svg)
        return null;

    try {
        return await pngFromSvg(svg);
    } catch (error) {
        return null;
    }
}

async function writePngClipboard(blob) {
    if (typeof ClipboardItem !== "function")
        return false;

    const clipboard = navigator.clipboard;
    if (!clipboard || typeof clipboard.write !== "function")
        return false;

    try {
        await clipboard.write([new ClipboardItem({
            "image/png": Promise.resolve(blob),
        })]);
        return true;
    } catch (error) {
        try {
            await clipboard.write([new ClipboardItem({
                "image/png": blob,
            })]);
            return true;
        } catch (retry) {
            return false;
        }
    }
}

async function writeSvgClipboard(text) {
    if (!clipboardAllowsType("image/svg+xml") && !clipboardAllowsType("text/plain"))
        return false;

    try {
        const types = {};
        if (clipboardAllowsType("image/svg+xml"))
            types["image/svg+xml"] = new Blob([text], { type: "image/svg+xml" });
        if (clipboardAllowsType("text/plain"))
            types["text/plain"] = new Blob([text], { type: "text/plain" });
        if (!types["image/svg+xml"] && !types["text/plain"])
            return false;

        await navigator.clipboard.write([new ClipboardItem(types)]);
        return true;
    } catch (error) {
        return false;
    }
}

async function copyVega() {
    const current = analyzeVegaState.result;
    const view = current && current.view;
    if (!view)
        throw new Error("Render the chart before copying it.");

    const png = await pngFromView(view);
    if (png && await writePngClipboard(png))
        return;

    const svg = typeof view.toSVG === "function" ? String(await view.toSVG() ?? "") : "";
    if (svg && await writeSvgClipboard(svg))
        return;

    if (svg && globalThis.appDb && typeof globalThis.appDb.copyText === "function") {
        try {
            await globalThis.appDb.copyText(svg);
            return;
        } catch (error) {
        }
    }

    throw new Error("Could not copy the chart.");
}

globalThis.analyzeVega = {
    render: renderVega,
    destroy: destroyVega,
    copy: copyVega,
};
