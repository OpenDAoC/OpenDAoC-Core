import test from "node:test";
import assert from "node:assert/strict";
import { validateSelect } from "../lib/database.js";

test("accepts explicit SELECTs", () => assert.equal(validateSelect("SELECT Name, Level FROM dolcharacters LIMIT 5"), "SELECT Name, Level FROM dolcharacters LIMIT 5"));
for (const sql of ["DELETE FROM dolcharacters", "SELECT * FROM dolcharacters", "SELECT Password FROM account", "SELECT Name FROM dolcharacters; DROP TABLE mob", "SELECT SLEEP(10)", "SELECT Name INTO OUTFILE 'x' FROM dolcharacters"])
  test(`rejects unsafe SQL: ${sql}`, () => assert.throws(() => validateSelect(sql)));
