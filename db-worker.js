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
        case "queryTable":
            return queryTable(message.sql);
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

const queryTableRowCap = 2000;

function queryTable(sql) {
    if (!db)
        throw new Error("Database is not open.");

    const statement = db.prepare(sql);
    try {
        const columns = statement.getColumnNames();
        if (!columns.length) {
            statement.step();
            return [{ columns: [], rows: [], truncated: false }];
        }

        const rows = [];
        let truncated = false;
        while (statement.step()) {
            if (rows.length >= queryTableRowCap) {
                truncated = true;
                break;
            }

            rows.push(statement.get().map(cellText));
        }

        return [{ columns, rows, truncated }];
    } finally {
        statement.free();
    }
}

function cellText(cell) {
    if (cell == null)
        return null;
    if (typeof cell === "string")
        return cell;
    if (cell instanceof Uint8Array) {
        let hex = "";
        const limit = Math.min(cell.length, 64);
        for (let index = 0; index < limit; index++)
            hex += cell[index].toString(16).padStart(2, "0");
        if (cell.length > limit)
            hex += "…";
        return "X'" + hex + "'";
    }
    return String(cell);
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
