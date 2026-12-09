# 🗄️ Part 1 — Database Schema (PostgreSQL)

Yeh exact tables, columns, types aur relationships hain. AI agent isse seedha migrations bana sakta hai.

```sql
-- ============ USERS & AUTH ============
CREATE TABLE users (
  id            UUID PRIMARY KEY DEFAULT gen_random_uuid(),
  username      VARCHAR(50) UNIQUE NOT NULL,
  password_hash TEXT NOT NULL,
  role          VARCHAR(20) NOT NULL CHECK (role IN ('admin','hr','guard')),
  full_name     VARCHAR(100),
  is_active     BOOLEAN DEFAULT TRUE,
  last_login_at TIMESTAMPTZ,
  created_at    TIMESTAMPTZ DEFAULT NOW()
);

-- ============ ORG STRUCTURE ============
CREATE TABLE departments (
  id         UUID PRIMARY KEY DEFAULT gen_random_uuid(),
  name       VARCHAR(100) UNIQUE NOT NULL,
  created_at TIMESTAMPTZ DEFAULT NOW()
);

CREATE TABLE shifts (
  id            UUID PRIMARY KEY DEFAULT gen_random_uuid(),
  name          VARCHAR(50) NOT NULL,
  start_time    TIME NOT NULL,
  end_time      TIME NOT NULL,
  grace_minutes INT DEFAULT 0,
  created_at    TIMESTAMPTZ DEFAULT NOW()
);

-- ============ DEVICES ============
CREATE TABLE devices (
  id            UUID PRIMARY KEY DEFAULT gen_random_uuid(),
  name          VARCHAR(100) NOT NULL,
  brand         VARCHAR(50) NOT NULL,          -- zkteco, hikvision, suprema, ...
  model         VARCHAR(50),
  serial_number VARCHAR(100),
  ip_address    VARCHAR(45) NOT NULL,
  port          INT NOT NULL,
  protocol      VARCHAR(30) NOT NULL,          -- tcp, udp, isapi, adms, mqtt, osdp
  status        VARCHAR(20) DEFAULT 'offline' CHECK (status IN ('online','offline','error')),
  last_seen_at  TIMESTAMPTZ,
  last_sync_at  TIMESTAMPTZ,
  config_json   JSONB DEFAULT '{}',            -- brand-specific settings
  created_at    TIMESTAMPTZ DEFAULT NOW()
);

-- ============ DOORS ============
CREATE TABLE doors (
  id         UUID PRIMARY KEY DEFAULT gen_random_uuid(),
  name       VARCHAR(100) NOT NULL,
  lock_type  VARCHAR(20) DEFAULT 'fail_secure' CHECK (lock_type IN ('fail_safe','fail_secure')),
  status     VARCHAR(20) DEFAULT 'locked' CHECK (status IN ('locked','unlocked','forced','held_open')),
  created_at TIMESTAMPTZ DEFAULT NOW()
);

-- Ek door par multiple devices (entry + exit readers) ho sakte hain
CREATE TABLE door_devices (
  door_id   UUID REFERENCES doors(id) ON DELETE CASCADE,
  device_id UUID REFERENCES devices(id) ON DELETE CASCADE,
  direction VARCHAR(10) DEFAULT 'both' CHECK (direction IN ('in','out','both')),
  PRIMARY KEY (door_id, device_id)
);

-- ============ HOLIDAYS & TIME ZONES ============
CREATE TABLE holiday_calendars (
  id   UUID PRIMARY KEY DEFAULT gen_random_uuid(),
  name VARCHAR(100) NOT NULL
);

CREATE TABLE holidays (
  id          UUID PRIMARY KEY DEFAULT gen_random_uuid(),
  calendar_id UUID REFERENCES holiday_calendars(id) ON DELETE CASCADE,
  date        DATE NOT NULL,
  name        VARCHAR(100) NOT NULL,
  UNIQUE (calendar_id, date)
);

CREATE TABLE time_zones (
  id                  UUID PRIMARY KEY DEFAULT gen_random_uuid(),
  name                VARCHAR(100) NOT NULL,
  holiday_calendar_id UUID REFERENCES holiday_calendars(id),
  is_24_7             BOOLEAN DEFAULT FALSE
);

CREATE TABLE time_zone_schedules (
  id           UUID PRIMARY KEY DEFAULT gen_random_uuid(),
  time_zone_id UUID REFERENCES time_zones(id) ON DELETE CASCADE,
  day_of_week  SMALLINT NOT NULL CHECK (day_of_week BETWEEN 0 AND 6), -- 0=Sun
  start_time   TIME NOT NULL,
  end_time     TIME NOT NULL
);

-- ============ ACCESS CONTROL ============
CREATE TABLE access_levels (
  id           UUID PRIMARY KEY DEFAULT gen_random_uuid(),
  name         VARCHAR(100) NOT NULL,
  time_zone_id UUID REFERENCES time_zones(id),
  description  TEXT
);

CREATE TABLE access_level_doors (
  access_level_id UUID REFERENCES access_levels(id) ON DELETE CASCADE,
  door_id         UUID REFERENCES doors(id) ON DELETE CASCADE,
  PRIMARY KEY (access_level_id, door_id)
);

-- ============ EMPLOYEES & CREDENTIALS ============
CREATE TABLE employees (
  id              UUID PRIMARY KEY DEFAULT gen_random_uuid(),
  emp_code        VARCHAR(50) UNIQUE NOT NULL,
  full_name       VARCHAR(100) NOT NULL,
  department_id   UUID REFERENCES departments(id),
  shift_id        UUID REFERENCES shifts(id),
  access_level_id UUID REFERENCES access_levels(id),
  status          VARCHAR(20) DEFAULT 'active' CHECK (status IN ('active','inactive','on_leave')),
  joined_at       DATE,
  created_at      TIMESTAMPTZ DEFAULT NOW()
);

-- Per-device credential (face/finger/card) — ek employee ke multiple ho sakte hain
CREATE TABLE employee_credentials (
  id             UUID PRIMARY KEY DEFAULT gen_random_uuid(),
  employee_id    UUID REFERENCES employees(id) ON DELETE CASCADE,
  device_id      UUID REFERENCES devices(id) ON DELETE CASCADE,
  credential_type VARCHAR(20) NOT NULL CHECK (credential_type IN ('face','fingerprint','card','pin')),
  template_ref   TEXT,                          -- device-side template ID / card number
  status         VARCHAR(20) DEFAULT 'active' CHECK (status IN ('active','pending','failed')),
  enrolled_at    TIMESTAMPTZ DEFAULT NOW(),
  UNIQUE (employee_id, device_id, credential_type)
);

-- Employee-specific door exception (override access level)
CREATE TABLE employee_door_overrides (
  id          UUID PRIMARY KEY DEFAULT gen_random_uuid(),
  employee_id UUID REFERENCES employees(id) ON DELETE CASCADE,
  door_id     UUID REFERENCES doors(id) ON DELETE CASCADE,
  allowed     BOOLEAN NOT NULL,
  valid_from  TIMESTAMPTZ,
  valid_to    TIMESTAMPTZ,
  reason      TEXT
);

-- ============ PUNCH POLICY ============
CREATE TABLE punch_policies (
  id                     UUID PRIMARY KEY DEFAULT gen_random_uuid(),
  name                   VARCHAR(100) NOT NULL,
  type                   VARCHAR(20) NOT NULL CHECK (type IN ('two_punch','four_punch','infinite')),
  duplicate_window_sec   INT DEFAULT 60,
  max_punches_per_day    INT,                    -- NULL = unlimited
  incomplete_handling    VARCHAR(30) DEFAULT 'mark_incomplete'
                         CHECK (incomplete_handling IN ('mark_incomplete','use_shift_end','treat_absent')),
  break_deduction_min    INT DEFAULT 0,
  is_default             BOOLEAN DEFAULT FALSE
);

-- ============ ATTENDANCE ============
-- Raw punches (device se jaisa aaya)
CREATE TABLE attendance_logs (
  id                UUID PRIMARY KEY DEFAULT gen_random_uuid(),
  employee_id       UUID REFERENCES employees(id),
  device_id         UUID REFERENCES devices(id),
  door_id           UUID REFERENCES doors(id),
  punch_time        TIMESTAMPTZ NOT NULL,
  verification_type VARCHAR(20) CHECK (verification_type IN ('face','fingerprint','card','pin','unknown')),
  direction         VARCHAR(10) DEFAULT 'unknown' CHECK (direction IN ('in','out','unknown')),
  is_processed      BOOLEAN DEFAULT FALSE,
  raw_payload       JSONB,
  created_at        TIMESTAMPTZ DEFAULT NOW()
);
CREATE INDEX idx_att_logs_emp_time ON attendance_logs (employee_id, punch_time);
CREATE INDEX idx_att_logs_time ON attendance_logs (punch_time);
CREATE INDEX idx_att_logs_unprocessed ON attendance_logs (is_processed) WHERE is_processed = FALSE;

-- Computed daily summary
CREATE TABLE attendance_summaries (
  id                  UUID PRIMARY KEY DEFAULT gen_random_uuid(),
  employee_id         UUID REFERENCES employees(id),
  date                DATE NOT NULL,
  policy_id           UUID REFERENCES punch_policies(id),
  first_in            TIMESTAMPTZ,
  last_out            TIMESTAMPTZ,
  total_work_minutes  INT DEFAULT 0,
  total_break_minutes INT DEFAULT 0,
  late_minutes        INT DEFAULT 0,
  early_out_minutes   INT DEFAULT 0,
  overtime_minutes    INT DEFAULT 0,
  status              VARCHAR(20) DEFAULT 'present'
                      CHECK (status IN ('present','absent','incomplete','leave','holiday','late','half_day')),
  computed_at         TIMESTAMPTZ DEFAULT NOW(),
  UNIQUE (employee_id, date)
);
CREATE INDEX idx_att_sum_date ON attendance_summaries (date);

-- IN/OUT pairs detail (Infinite policy ke liye)
CREATE TABLE attendance_punch_pairs (
  id               UUID PRIMARY KEY DEFAULT gen_random_uuid(),
  summary_id       UUID REFERENCES attendance_summaries(id) ON DELETE CASCADE,
  pair_index       INT NOT NULL,
  in_time          TIMESTAMPTZ NOT NULL,
  out_time         TIMESTAMPTZ,
  duration_minutes INT,
  is_break         BOOLEAN DEFAULT FALSE
);

-- ============ DOOR EVENTS ============
CREATE TABLE door_events (
  id          UUID PRIMARY KEY DEFAULT gen_random_uuid(),
  employee_id UUID REFERENCES employees(id),
  door_id     UUID REFERENCES doors(id),
  device_id   UUID REFERENCES devices(id),
  event_time  TIMESTAMPTZ NOT NULL,
  result      VARCHAR(20) NOT NULL
              CHECK (result IN ('granted','denied','forced','held_open','emergency_unlock')),
  reason      VARCHAR(100),
  acknowledged_at TIMESTAMPTZ,
  acknowledged_by UUID REFERENCES users(id),
  created_at  TIMESTAMPTZ DEFAULT NOW()
);
CREATE INDEX idx_door_events_time ON door_events (event_time);
CREATE INDEX idx_door_events_denied ON door_events (result) WHERE result = 'denied';

-- ============ LICENSE ============
CREATE TABLE licenses (
  id           UUID PRIMARY KEY DEFAULT gen_random_uuid(),
  hwid         VARCHAR(255) NOT NULL,
  issued_at    TIMESTAMPTZ NOT NULL,
  expires_at   TIMESTAMPTZ NOT NULL,
  grace_days   INT NOT NULL DEFAULT 0,
  customer_name VARCHAR(100) NOT NULL DEFAULT '',
  customer_email VARCHAR(254) NOT NULL DEFAULT '',
  features     JSONB DEFAULT '{}',
  signature    TEXT NOT NULL,                   -- vendor-signed
  key_id       VARCHAR(100) NOT NULL DEFAULT '',
  status       VARCHAR(20) DEFAULT 'active' CHECK (status IN ('active','expired','revoked','grace')),
  activated_at TIMESTAMPTZ DEFAULT NOW()
);

CREATE TABLE renewal_requests (
  id           UUID PRIMARY KEY DEFAULT gen_random_uuid(),
  hwid         VARCHAR(255) NOT NULL,
  requested_at TIMESTAMPTZ DEFAULT NOW(),
  status       VARCHAR(20) DEFAULT 'pending' CHECK (status IN ('pending','fulfilled','rejected')),
  license_id   UUID REFERENCES licenses(id),
  customer_name VARCHAR(100) NOT NULL,
  notes         TEXT
);

-- ============ AUDIT & SETTINGS ============
CREATE TABLE audit_logs (
  id          UUID PRIMARY KEY DEFAULT gen_random_uuid(),
  user_id     UUID REFERENCES users(id),
  action      VARCHAR(100) NOT NULL,            -- device.add, employee.update, license.import
  entity_type VARCHAR(50),
  entity_id   UUID,
  details     JSONB,
  ip_address  VARCHAR(45),
  created_at  TIMESTAMPTZ DEFAULT NOW()
);
CREATE INDEX idx_audit_time ON audit_logs (created_at);

CREATE TABLE system_settings (
  key        VARCHAR(100) PRIMARY KEY,
  value      JSONB NOT NULL,
  updated_at TIMESTAMPTZ DEFAULT NOW()
);
```

**Key Design Notes:**
- `door_devices` junction table — ek door par multiple readers (entry/exit) possible.
- `attendance_logs` = raw punches (kabhi delete nahi hote) → audit trail.
- `attendance_summaries` + `attendance_punch_pairs` = computed output (dobara generate ho sakta hai).
- `employee_door_overrides` = access level ke upar specific exception.
- `licenses.signature` = vendor-signed, offline verify hota hai.

---

# 🔌 Part 2 — API Endpoints (REST)

Base URL: `/api/v1` · Auth: JWT Bearer token (login se milta hai) · Role-based access per endpoint.

## 🔐 Auth
| Method | Endpoint | Description | Role |
|--------|----------|-------------|------|
| POST | `/auth/login` | Username/password → JWT | Public |
| POST | `/auth/logout` | Token invalidate | Any |
| GET | `/auth/me` | Current user info | Any |
| POST | `/auth/change-password` | Password change | Any |

## 🖥️ Devices
| Method | Endpoint | Description |
|--------|----------|-------------|
| GET | `/devices` | List all devices |
| POST | `/devices` | Add device (brand, ip, port, protocol) |
| GET | `/devices/:id` | Device detail |
| PUT | `/devices/:id` | Update config |
| DELETE | `/devices/:id` | Remove device |
| POST | `/devices/:id/test-connection` | Reachability test |
| POST | `/devices/:id/connect` | Connect / initialize |
| GET | `/devices/:id/info` | Live info (model, firmware, users, logs count) |
| POST | `/devices/:id/pull-users` | Device users → DB |
| POST | `/devices/:id/push-users` | DB users → device |
| POST | `/devices/:id/pull-logs` | Attendance/access logs fetch |
| POST | `/devices/:id/sync` | Full sync (users + logs + access rules) |
| POST | `/devices/:id/unlock` | Manual door unlock (admin only) |
| GET | `/devices/:id/status` | Online/offline + last_seen |

## 🚪 Doors & Access
| Method | Endpoint | Description |
|--------|----------|-------------|
| GET | `/doors` | List doors |
| POST | `/doors` | Add door |
| PUT | `/doors/:id` | Update door |
| DELETE | `/doors/:id` | Remove door |
| POST | `/doors/:id/devices` | Link device to door (direction in/out/both) |
| DELETE | `/doors/:id/devices/:deviceId` | Unlink |
| GET | `/doors/:id/status` | Live status (locked/forced/held) |
| POST | `/doors/:id/unlock` | Unlock (admin) |
| POST | `/doors/unlock-all` | 🚨 Emergency unlock all |
| POST | `/doors/:id/lock` | Lock |

## ⏰ Time Zones & Holidays
| Method | Endpoint | Description |
|--------|----------|-------------|
| GET/POST | `/time-zones` | List / create |
| PUT/DELETE | `/time-zones/:id` | Update / delete |
| GET/POST | `/time-zones/:id/schedules` | Day-wise schedules |
| GET/POST | `/holiday-calendars` | List / create |
| GET/POST | `/holiday-calendars/:id/holidays` | List / add holidays |

## 🎫 Access Levels
| Method | Endpoint | Description |
|--------|----------|-------------|
| GET/POST | `/access-levels` | List / create (name + time_zone) |
| PUT/DELETE | `/access-levels/:id` | Update / delete |
| POST | `/access-levels/:id/doors` | Add doors to level |
| DELETE | `/access-levels/:id/doors/:doorId` | Remove door |
| POST | `/access-levels/:id/apply` | Sync to all assigned devices |

## 👥 Employees
| Method | Endpoint | Description |
|--------|----------|-------------|
| GET | `/employees` | List (filter: dept, status, search) |
| POST | `/employees` | Add employee |
| GET/PUT/DELETE | `/employees/:id` | Detail / update / delete |
| POST | `/employees/:id/credentials` | Add credential (type + device) |
| POST | `/employees/:id/credentials/:cid/enroll` | Trigger device-side enrollment |
| DELETE | `/employees/:id/credentials/:cid` | Remove credential |
| POST | `/employees/:id/access-level` | Assign access level |
| GET/POST | `/employees/:id/overrides` | Door-specific overrides |
| DELETE | `/employees/:id/overrides/:oid` | Remove override |
| POST | `/employees/:id/sync` | Push employee + rights to all devices |

## 📊 Attendance
| Method | Endpoint | Description |
|--------|----------|-------------|
| GET | `/attendance/logs` | Raw punches (filter: emp, date, device) |
| GET | `/attendance/summaries` | Daily summaries (filter: emp, date range, status) |
| GET | `/attendance/summaries/:empId/:date` | Single day detail + pairs |
| POST | `/attendance/recompute` | Recompute summaries (date range) |
| GET | `/attendance/live` | Real-time punch feed (SSE / WebSocket) |

## 🧮 Punch Policies
| Method | Endpoint | Description |
|--------|----------|-------------|
| GET/POST | `/punch-policies` | List / create |
| PUT/DELETE | `/punch-policies/:id` | Update / delete |
| POST | `/punch-policies/:id/set-default` | Set as default |

## 🚨 Door Events
| Method | Endpoint | Description |
|--------|----------|-------------|
| GET | `/door-events` | Filter: door, emp, result, date range |
| GET | `/door-events/live` | Real-time feed (SSE/WebSocket) |
| GET | `/door-events/alarms` | Active alarms (forced/held) |
| POST | `/door-events/alarms/:id/ack` | Acknowledge alarm |

## 📈 Reports
| Method | Endpoint | Description |
|--------|----------|-------------|
| GET | `/reports/attendance/daily` | Daily attendance report |
| GET | `/reports/attendance/monthly` | Monthly (emp/dept wise) |
| GET | `/reports/late-early` | Late / early-out |
| GET | `/reports/overtime` | Overtime |
| GET | `/reports/absent` | Absent list |
| GET | `/reports/access-log` | Door-wise access log |
| GET | `/reports/denied-access` | Denied attempts |
| GET | `/reports/movement/:empId` | Employee door movement timeline |
| GET | `/reports/export` | Query param: format=excel\|pdf |

## 🔑 License
| Method | Endpoint | Description |
|--------|----------|-------------|
| GET | `/license/status` | Current license (expiry, days left, status) |
| GET | `/license/hwid` | This machine's hardware fingerprint |
| POST | `/license/import` | Upload signed license file |
| POST | `/license/renewal-request` | Generate renewal request (HWID + signed) |
| GET | `/license/history` | Past licenses |
| POST | `/license/verify` | Manual verify (clock-tamper check) |

## 🛡️ Audit & Settings
| Method | Endpoint | Description |
|--------|----------|-------------|
| GET | `/audit-logs` | Filter by user, action, date |
| GET/PUT | `/settings` | System settings (get/update) |
| GET | `/settings/backup` | Download DB backup |
| POST | `/settings/restore` | Upload restore |

## 📡 Real-time (WebSocket / SSE)
| Channel | Events |
|---------|--------|
| `/ws/attendance` | `punch.received`, `summary.updated` |
| `/ws/doors` | `door.opened`, `door.forced`, `door.held`, `alarm.ack` |
| `/ws/devices` | `device.online`, `device.offline`, `device.error` |
| `/ws/license` | `license.expiring`, `license.expired` |

---
