FROM python:3.11-slim

ENV PYTHONDONTWRITEBYTECODE=1 \
    PYTHONUNBUFFERED=1 \
    PORT=8090

WORKDIR /app

# Install CPU-friendly Tesseract + OpenCV runtime libs + curl for healthcheck & tessdata
RUN apt-get update && apt-get install -y --no-install-recommends \
    tesseract-ocr \
    tesseract-ocr-eng \
    libglib2.0-0 \
    libgl1 \
    libgomp1 \
    curl \
    && rm -rf /var/lib/apt/lists/*

# Best-effort fetch of OCR-B traineddata specifically tuned for passport MRZ lines
RUN TESSDATA_DIR="$(find /usr/share/tesseract-ocr -type d -name tessdata | head -n 1)" && \
    if [ -n "$TESSDATA_DIR" ]; then \
      curl -fsSL https://github.com/Shreeshrii/tessdata_ocrb/raw/master/ocrb.traineddata -o "$TESSDATA_DIR/ocrb.traineddata" || true; \
    fi

COPY requirements.txt .
RUN pip install --no-cache-dir -r requirements.txt

COPY app ./app

EXPOSE 8090

HEALTHCHECK --interval=30s --timeout=5s --start-period=15s --retries=3 \
  CMD curl -fsS http://localhost:8090/health || exit 1

CMD ["uvicorn", "app.main:app", "--host", "0.0.0.0", "--port", "8090", "--workers", "2"]
