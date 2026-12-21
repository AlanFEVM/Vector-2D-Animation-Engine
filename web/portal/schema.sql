CREATE TABLE IF NOT EXISTS admins(
 id INTEGER PRIMARY KEY CHECK(id IN(1,2)),username TEXT UNIQUE COLLATE NOCASE NOT NULL,
 verifier TEXT NOT NULL, mustChange INTEGER DEFAULT 1, session TEXT UNIQUE, expires INTEGER DEFAULT 0
);
CREATE TABLE IF NOT EXISTS feedback(
 id INTEGER PRIMARY KEY AUTOINCREMENT, receipt TEXT UNIQUE NOT NULL, requestId TEXT UNIQUE,
 title TEXT NOT NULL,text TEXT NOT NULL,contact TEXT NOT NULL,source TEXT NOT NULL,version TEXT NOT NULL,type INTEGER NOT NULL,
 date TEXT DEFAULT (strftime('%Y-%m-%dT%H:%M:%SZ','now')), status INTEGER DEFAULT 1, note TEXT DEFAULT '',reply TEXT DEFAULT '',
 star INTEGER DEFAULT 0,archived INTEGER DEFAULT 0,owner INTEGER REFERENCES admins(id),revision INTEGER DEFAULT 1,actor INTEGER
);
CREATE TABLE IF NOT EXISTS plugins(
 id INTEGER PRIMARY KEY AUTOINCREMENT,name TEXT COLLATE NOCASE UNIQUE NOT NULL,version TEXT NOT NULL,url TEXT NOT NULL,
 description TEXT NOT NULL,revision INTEGER DEFAULT 1,deleted INTEGER DEFAULT 0,actor INTEGER
);
CREATE TABLE IF NOT EXISTS releases(
 id INTEGER PRIMARY KEY,version TEXT UNIQUE NOT NULL,rank INTEGER UNIQUE NOT NULL,url TEXT NOT NULL UNIQUE,
 sha256 TEXT NOT NULL,description TEXT NOT NULL,date TEXT NOT NULL,revision INTEGER DEFAULT 1,actor INTEGER
);
CREATE TABLE IF NOT EXISTS documents(
 slug TEXT PRIMARY KEY,body TEXT NOT NULL,revision INTEGER DEFAULT 1,actor INTEGER,updated TEXT DEFAULT CURRENT_TIMESTAMP
);
CREATE TABLE IF NOT EXISTS history(
 slug TEXT,revision INTEGER,body TEXT NOT NULL,actor INTEGER,updated TEXT,PRIMARY KEY(slug,revision)
);
CREATE TRIGGER IF NOT EXISTS archive_document BEFORE UPDATE ON documents BEGIN
 INSERT INTO history VALUES(OLD.slug,OLD.revision,OLD.body,OLD.actor,OLD.updated);
END;
CREATE TABLE IF NOT EXISTS audit(id INTEGER PRIMARY KEY,actor INTEGER,action TEXT,target TEXT,revision INTEGER,at TEXT DEFAULT CURRENT_TIMESTAMP);
CREATE TABLE IF NOT EXISTS limits(bucket TEXT PRIMARY KEY,hits INTEGER,expires INTEGER);
CREATE INDEX IF NOT EXISTS limits_expiry ON limits(expires);
INSERT OR IGNORE INTO releases(version,rank,url,sha256,description,date) VALUES
 ('0.1.9',1000009,'https://github.com/AlanFEVM/Vector-2D-Animation-Engine/releases/download/v0.1.9/VectorAnimationEngine-0.1.9-win-x64.exe','e5363a37d63d1206dedd48deb52f720eef4ea30714a02f2572336b32890b0b7f','Windows x64','2026-07-30'),
 ('0.1.7',1000007,'https://github.com/AlanFEVM/Vector-2D-Animation-Engine/releases/download/v0.1.7/VectorAnimationEngine-0.1.7-win-x64.exe','653874e81e2ebb09dcaea37e9bfaf24503e264d1a3c415a83582d02ab8a636a0','Windows x64','2026-07-29');
CREATE TRIGGER IF NOT EXISTS audit_feedback_INSERT AFTER INSERT ON feedback WHEN NEW.actor IS NOT NULL BEGIN INSERT INTO audit(actor,action,target,revision) VALUES(NEW.actor,'feedback INSERT',NEW.id,NEW.revision); END;
CREATE TRIGGER IF NOT EXISTS audit_feedback_UPDATE AFTER UPDATE ON feedback WHEN NEW.actor IS NOT NULL BEGIN INSERT INTO audit(actor,action,target,revision) VALUES(NEW.actor,'feedback UPDATE',NEW.id,NEW.revision); END;
CREATE TRIGGER IF NOT EXISTS audit_plugins_INSERT AFTER INSERT ON plugins WHEN NEW.actor IS NOT NULL BEGIN INSERT INTO audit(actor,action,target,revision) VALUES(NEW.actor,'plugins INSERT',NEW.id,NEW.revision); END;
CREATE TRIGGER IF NOT EXISTS audit_plugins_UPDATE AFTER UPDATE ON plugins WHEN NEW.actor IS NOT NULL BEGIN INSERT INTO audit(actor,action,target,revision) VALUES(NEW.actor,'plugins UPDATE',NEW.id,NEW.revision); END;
CREATE TRIGGER IF NOT EXISTS audit_releases_INSERT AFTER INSERT ON releases WHEN NEW.actor IS NOT NULL BEGIN INSERT INTO audit(actor,action,target,revision) VALUES(NEW.actor,'releases INSERT',NEW.id,NEW.revision); END;
CREATE TRIGGER IF NOT EXISTS audit_releases_UPDATE AFTER UPDATE ON releases WHEN NEW.actor IS NOT NULL BEGIN INSERT INTO audit(actor,action,target,revision) VALUES(NEW.actor,'releases UPDATE',NEW.id,NEW.revision); END;
CREATE TRIGGER IF NOT EXISTS audit_documents_INSERT AFTER INSERT ON documents WHEN NEW.actor IS NOT NULL BEGIN INSERT INTO audit(actor,action,target,revision) VALUES(NEW.actor,'documents INSERT',NEW.slug,NEW.revision); END;
CREATE TRIGGER IF NOT EXISTS audit_documents_UPDATE AFTER UPDATE ON documents WHEN NEW.actor IS NOT NULL BEGIN INSERT INTO audit(actor,action,target,revision) VALUES(NEW.actor,'documents UPDATE',NEW.slug,NEW.revision); END;
UPDATE releases SET description='为绘制图层和场景图层加入全部 27 种混合模式，并完善图层颜色和轮廓显示。' WHERE version='0.1.9' AND description='Windows x64' AND revision=1;
UPDATE releases SET description='修复多个描边交点处的填色编辑，并让正式版更新变成简单的替换 EXE。' WHERE version='0.1.7' AND description='Windows x64' AND revision=1;
