#!/bin/sh
set -e
program="$1"; shift
case "$program" in
  web) cd /app/web && exec dotnet YourFeed.Web.dll "$@" ;;
  collector) cd /app/collector && exec dotnet YourFeed.Collector.dll "$@" ;;
  *) echo "Usage: web | collector <command>" >&2; exit 64 ;;
esac
