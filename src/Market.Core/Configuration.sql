CREATE TABLE installation (
 singleton INTEGER PRIMARY KEY CHECK(singleton=1), customer TEXT NOT NULL, installation TEXT NOT NULL,
 revision INTEGER NOT NULL DEFAULT 0 CHECK(revision>=0)
) STRICT;
INSERT INTO installation(singleton,customer,installation) VALUES(1,lower(hex(randomblob(16))),lower(hex(randomblob(16))));
CREATE TABLE configuration_history (
 revision INTEGER PRIMARY KEY CHECK(revision>0), document TEXT NOT NULL, applied TEXT NOT NULL,
 actor TEXT NOT NULL REFERENCES employee(id)
) STRICT;
CREATE TRIGGER configuration_immutable BEFORE UPDATE ON configuration_history BEGIN SELECT RAISE(ABORT,'Immutable configuration'); END;
CREATE TRIGGER configuration_retained BEFORE DELETE ON configuration_history BEGIN SELECT RAISE(ABORT,'Retain configuration history'); END;
CREATE TRIGGER installation_guard BEFORE UPDATE ON installation
WHEN NEW.customer<>OLD.customer OR NEW.installation<>OLD.installation OR NEW.revision<=OLD.revision
BEGIN SELECT RAISE(ABORT,'Invalid installation change'); END;
CREATE TABLE employee_role(name TEXT PRIMARY KEY COLLATE NOCASE, permissions TEXT NOT NULL) STRICT;
CREATE TABLE role_assignment(employee TEXT PRIMARY KEY REFERENCES employee(id), role TEXT NOT NULL REFERENCES employee_role(name)) STRICT;
CREATE INDEX assigned_role ON role_assignment(role);
PRAGMA user_version=11;
