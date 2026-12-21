"""settings.json 을 CDN(S3 호환 API)에 올린다.

사용법:
    python tools/push_settings.py [올릴 파일]        (기본: settings/settings.json)
    python tools/push_settings.py --get              (현재 원격 내용을 출력)

키는 프로젝트 루트의 .env (CDN_ACCESS_KEY, CDN_SECRET_KEY) 에서 읽는다.
표준 라이브러리만 사용 (AWS SigV4 직접 서명).
"""
import datetime
import hashlib
import hmac
import json
import pathlib
import sys
import urllib.error
import urllib.request

ROOT = pathlib.Path(__file__).resolve().parent.parent
HOST = "file.jamku.me"
BUCKET = "so0420"
KEY = "tidy_up_christmas_shop/settings.json"
REGION = "us-east-1"
PUBLIC_URL = f"https://{HOST}/files/{BUCKET}/{KEY}"


def load_env():
    env = {}
    for line in (ROOT / ".env").read_text(encoding="utf-8").splitlines():
        line = line.strip()
        if line and not line.startswith("#") and "=" in line:
            k, v = line.split("=", 1)
            env[k.strip()] = v.strip().strip('"').strip("'")
    return env["CDN_ACCESS_KEY"], env["CDN_SECRET_KEY"]


def sign(key, msg):
    return hmac.new(key, msg.encode("utf-8"), hashlib.sha256).digest()


def put(body: bytes):
    access, secret = load_env()
    now = datetime.datetime.now(datetime.timezone.utc)
    amz_date = now.strftime("%Y%m%dT%H%M%SZ")
    day = now.strftime("%Y%m%d")
    path = f"/s3/{BUCKET}/{KEY}"
    payload_hash = hashlib.sha256(body).hexdigest()
    headers = {
        "cache-control": "no-cache",
        "content-type": "application/json",
        "host": HOST,
        "x-amz-content-sha256": payload_hash,
        "x-amz-date": amz_date,
    }
    signed = ";".join(sorted(headers))
    canonical = "\n".join(
        ["PUT", path, "", "".join(f"{k}:{headers[k]}\n" for k in sorted(headers)), signed, payload_hash]
    )
    scope = f"{day}/{REGION}/s3/aws4_request"
    to_sign = "\n".join(
        ["AWS4-HMAC-SHA256", amz_date, scope, hashlib.sha256(canonical.encode("utf-8")).hexdigest()]
    )
    k = sign(sign(sign(sign(("AWS4" + secret).encode("utf-8"), day), REGION), "s3"), "aws4_request")
    signature = hmac.new(k, to_sign.encode("utf-8"), hashlib.sha256).hexdigest()
    headers["authorization"] = (
        f"AWS4-HMAC-SHA256 Credential={access}/{scope}, SignedHeaders={signed}, Signature={signature}"
    )
    del headers["host"]
    req = urllib.request.Request(f"https://{HOST}{path}", data=body, method="PUT", headers=headers)
    try:
        with urllib.request.urlopen(req, timeout=30) as r:
            return r.status, r.read().decode("utf-8", "replace")
    except urllib.error.HTTPError as e:
        return e.code, e.read().decode("utf-8", "replace")


def main():
    sys.stdout.reconfigure(encoding="utf-8")
    if len(sys.argv) > 1 and sys.argv[1] == "--get":
        with urllib.request.urlopen(PUBLIC_URL, timeout=30) as r:
            print(r.read().decode("utf-8"))
        return 0
    src = pathlib.Path(sys.argv[1]) if len(sys.argv) > 1 else ROOT / "settings" / "settings.json"
    body = src.read_bytes()
    try:
        json.loads(body.decode("utf-8-sig"))
    except Exception as e:  # 깨진 JSON 은 올리지 않는다
        print(f"JSON 오류, 올리지 않음: {e}")
        return 2
    if body.startswith(b"\xef\xbb\xbf"):
        body = body[3:]
    status, text = put(body)
    print(f"PUT {KEY} -> HTTP {status} ({len(body)} bytes)")
    if status >= 300:
        print(text[:500])
        return 1
    print(PUBLIC_URL)
    return 0


if __name__ == "__main__":
    sys.exit(main())
