"""Create local-only credentials for a fresh personal HRMS checkout."""
import base64
import hashlib
import json
import os
from pathlib import Path
import secrets
import struct

root = Path(__file__).resolve().parents[1]
secret_file = (Path.home() / ".microsoft/usersecrets"
               / "lameehao-hrms-personal-development/secrets.json")
env_file = root / ".env"
login_file = root / ".personal-login"
hash_file = root / ".personal-seed-password-hash"
paths = [env_file, login_file, hash_file, secret_file]

if any(path.exists() for path in paths):
    raise SystemExit("Local credentials already exist. Leave them in place and run the Docker setup script.")

sql_password = "SqlDemo!7" + secrets.token_hex(18)
demo_password = "HrmsDemo!7" + secrets.token_hex(14)
salt = secrets.token_bytes(16)
iterations = 100_000
subkey = hashlib.pbkdf2_hmac("sha512", demo_password.encode(), salt, iterations, 32)
# ASP.NET Core Identity v3 password hash format using PBKDF2-HMAC-SHA512.
password_hash = base64.b64encode(
    bytes([1]) + struct.pack(">III", 2, iterations, len(salt)) + salt + subkey
).decode()

connection = (
    f"Server=127.0.0.1,14345;Database=HRMS;User Id=sa;Password={sql_password};"
    "Encrypt=True;TrustServerCertificate=True"
)
secret_file.parent.mkdir(parents=True, mode=0o700, exist_ok=True)
contents = [
    f"MSSQL_SA_PASSWORD={sql_password}\nMSSQL_PORT=14345\n"
    "HRMS_DATABASE=HRMS\nHRMS_SQL_CONTAINER=lameehao-hrms-sqlserver\n",
    f"Email: developer@hrms.example.invalid\nPassword: {demo_password}\n",
    password_hash + "\n",
    json.dumps({"ConnectionStrings:HRMS": connection}) + "\n",
]
for path, content in zip(paths, contents):
    with os.fdopen(os.open(path, os.O_WRONLY | os.O_CREAT | os.O_EXCL, 0o600), "w") as file:
        file.write(content)

print("Created local Docker credentials. Demo sign-in details are in .personal-login.")
