const directoryName = "ot-labeling";
const databaseName = "labeling.sqlite";
const manifestName = "manifest.json";

export async function beforeStart() {
    const database = await startWorker();

    globalThis.appDb = {
        query(sql, params) {
            return database.query(sql, params);
        },

        verseIds(sql) {
            return database.verseIds(sql);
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
            const chunks = [];
            let received = 0;
            let reportedAt = 0;
            const reader = response.body.getReader();
            while (true) {
                const step = await reader.read();
                if (step.done)
                    break;

                chunks.push(step.value);
                received += step.value.length;
                const now = performance.now();
                if (progress && (received === expected || now - reportedAt >= 100)) {
                    reportedAt = now;
                    await progress.invokeMethodAsync("Report", received, expected);
                }
            }

            if (progress)
                await progress.invokeMethodAsync("Report", received, expected);

            const bytes = new Uint8Array(received);
            let offset = 0;
            for (const chunk of chunks) {
                bytes.set(chunk, offset);
                offset += chunk.length;
            }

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

        verseIds(sql) {
            return call("verseIds", { sql });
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
    return item.chart.options.indexAxis === "y" ? item.parsed.x : item.parsed.y;
}

function tooltipLine(item) {
    const matchedList = item.dataset.matched || [];
    const totalList = item.dataset.totals || [];
    const placeList = item.dataset.places || [];
    const matched = Number(matchedList[item.dataIndex]);
    const total = Number(totalList[item.dataIndex]);
    const place = placeList[item.dataIndex] || "";
    const percent = !Number.isFinite(matched) || !Number.isFinite(total) || total <= 0
        ? 0
        : matched * 100 / total;
    return wholeText(matched) + " matched / " + wholeText(total) + " total in " + place + " (" + percentText(percent) + ")";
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
    const horizontal = !!spec.horizontal;
    const stacked = !!spec.stacked;
    const valueTicks = {
        callback(value) {
            return percentText(value);
        },
    };
    const categoryTicks = horizontal
        ? { autoSkip: false }
        : { autoSkip: false, maxRotation: 45, minRotation: 0 };

    const chart = new Chart(canvas, {
        type: "bar",
        data: {
            labels: spec.labels || [],
            datasets: spec.series.map(function (series) {
                return {
                    label: series.label,
                    data: series.data,
                    matched: series.matched || [],
                    totals: series.totals || [],
                    places: series.places || [],
                    backgroundColor: series.colors,
                    borderWidth: 0,
                    borderRadius: 2,
                    maxBarThickness: spec.maxBarThickness || 32,
                    stack: stacked ? "matches" : undefined,
                };
            }),
        },
        options: {
            indexAxis: horizontal ? "y" : "x",
            responsive: true,
            maintainAspectRatio: false,
            interaction: { mode: "index", intersect: false },
            scales: {
                x: horizontal
                    ? { stacked: stacked, beginAtZero: true, ticks: valueTicks }
                    : { stacked: stacked, ticks: categoryTicks },
                y: horizontal
                    ? { stacked: stacked, ticks: categoryTicks }
                    : { stacked: stacked, beginAtZero: true, ticks: valueTicks },
            },
            plugins: {
                legend: {
                    display: !!spec.legend,
                    position: "bottom",
                    labels: { boxWidth: 12, boxHeight: 12 },
                },
                tooltip: {
                    displayColors: false,
                    filter(item) {
                        const raw = parsedValue(item);
                        return raw !== null && raw !== undefined && !Number.isNaN(raw);
                    },
                    callbacks: {
                        title() {
                            return null;
                        },
                        label(item) {
                            return tooltipLine(item);
                        },
                    },
                },
            },
        },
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

function clipboardAllowsSvg() {
    if (typeof ClipboardItem !== "function")
        return false;

    const clipboard = navigator.clipboard;
    if (!clipboard || typeof clipboard.write !== "function")
        return false;
    if (typeof ClipboardItem.supports !== "function")
        return true;

    try {
        return ClipboardItem.supports("text/plain") && ClipboardItem.supports("image/svg+xml");
    } catch (error) {
        return false;
    }
}

async function writeSvgClipboard(text) {
    if (!clipboardAllowsSvg())
        return false;

    try {
        const item = new ClipboardItem({
            "text/plain": new Blob([text], { type: "text/plain" }),
            "image/svg+xml": new Blob([text], { type: "image/svg+xml" }),
        });
        await navigator.clipboard.write([item]);
        return true;
    } catch (error) {
        return false;
    }
}

async function copyVega() {
    const current = analyzeVegaState.result;
    const view = current && current.view;
    if (!view || typeof view.toSVG !== "function")
        throw new Error("Render the chart before copying it.");

    const svg = await view.toSVG();
    const text = String(svg ?? "");
    if (!text)
        throw new Error("The chart did not produce an SVG.");

    if (await writeSvgClipboard(text))
        return;

    if (!globalThis.appDb || typeof globalThis.appDb.copyText !== "function")
        throw new Error("Could not copy the chart.");

    try {
        await globalThis.appDb.copyText(text);
    } catch (error) {
        throw new Error("Could not copy the chart.");
    }
}

globalThis.analyzeVega = {
    render: renderVega,
    destroy: destroyVega,
    copy: copyVega,
};
