import initSqlJs from "https://cdn.jsdelivr.net/npm/sql.js@1.12.0/+esm";

const sqlWasmUrl = "https://cdn.jsdelivr.net/npm/sql.js@1.12.0/dist/sql-wasm.wasm";

let SQL;
let db;
const queue = [];
let draining = false;

self.onmessage = (event) => {
    queue.push(event.data);
    drain();
};

try {
    SQL = await initSqlJs({
        locateFile: () => sqlWasmUrl
    });
} catch (error) {
    self.postMessage({
        op: "failed",
        error: error && error.message ? error.message : String(error)
    });
    throw error;
}

self.postMessage({ op: "ready" });
drain();

function drain() {
    if (draining || !SQL)
        return;

    draining = true;
    try {
        while (queue.length > 0) {
            const message = queue.shift();
            try {
                const result = execute(message);
                self.postMessage({ id: message.id, ok: true, result });
            } catch (error) {
                self.postMessage({
                    id: message.id,
                    ok: false,
                    error: error && error.message ? error.message : String(error)
                });
            }
        }
    } finally {
        draining = false;
    }
}

function execute(message) {
    switch (message.op) {
        case "query":
            return query(message.sql, message.params);
        case "verseIds":
            return verseIds(message.sql);
        case "open":
            open(message.buffer);
            return null;
        case "close":
            close();
            return null;
        default:
            throw new Error("Unknown database operation.");
    }
}

function query(sql, params) {
    if (!db)
        throw new Error("Database is not open.");

    const statement = db.prepare(sql);
    try {
        if (params && params.length)
            statement.bind(params);

        const rows = [];
        while (statement.step())
            rows.push(statement.getAsObject());

        return rows;
    } finally {
        statement.free();
    }
}

function verseIds(sql) {
    if (!db)
        throw new Error("Database is not open.");

    const statement = db.prepare(sql);
    try {
        const columns = statement.getColumnNames();
        let verseColumn = -1;
        for (let index = 0; index < columns.length; index++) {
            if (String(columns[index]).trim().toLowerCase() === "verseid") {
                verseColumn = index;
                break;
            }
        }
        if (verseColumn < 0)
            throw new Error("The result has no VerseId column.");

        const ids = [];
        while (statement.step()) {
            const value = statement.get()[verseColumn];
            if (typeof value !== "number" || !Number.isInteger(value) || value < 1 || value > 2147483647)
                throw new Error("VerseId values must be integers.");

            ids.push(value);
        }

        return ids;
    } finally {
        statement.free();
    }
}

function open(buffer) {
    const next = new SQL.Database(new Uint8Array(buffer));
    if (db)
        db.close();

    db = next;
}

function close() {
    if (!db)
        return;

    db.close();
    db = null;
}
