"""MaaUma stateful actions; screen operations remain in pipeline JSON."""

import json
import logging
import re
import sys
import time
import unicodedata
from pathlib import Path

# Import the agent package before any classes that initialize MaaFramework.
from maa.agent.agent_server import AgentServer
from maa.context import Context
from maa.custom_action import CustomAction

# Register the specialized actions on the same AgentServer.
import daily_legend
import training


LOG = logging.getLogger("maauma.daily_race")


def read_number(context: Context, node: str):
    """Return one numeric OCR result and its current, normalized screen box."""
    job = context.tasker.controller.post_screencap().wait()
    if not job.succeeded or context.tasker.stopping:
        return None
    return read_number_from_frame(context, node, job.get())


def read_number_from_frame(context: Context, node: str, image):
    detail = context.run_recognition(node, image)
    if not detail or not detail.hit:
        LOG.warning("No number recognized in %s", node)
        return None

    candidates = []
    for result in detail.filtered_results:
        text = unicodedata.normalize("NFKC", result.text)
        digits = re.sub(r"[\s,]", "", text)
        if re.fullmatch(r"[0-9]+", digits):
            candidates.append((int(digits), tuple(result.box)))
    if len(candidates) != 1:
        LOG.warning("Expected one number; found %s: %s", len(candidates), candidates)
        return None
    return candidates[0]


def active(context: Context, deadline: float) -> bool:
    return not context.tasker.stopping and time.monotonic() < deadline


@AgentServer.custom_action("ClubSelectRequestFlag")
class ClubSelectRequestFlag(CustomAction):
    def run(self, context: Context, argv: CustomAction.RunArg) -> bool:
        log = logging.getLogger("maauma.club")
        try:
            params = json.loads(argv.custom_action_param)
            deadline = time.monotonic() + params["timeout_ms"] / 1000
            previous_center = None
            initial_check = True
            while active(context, deadline):
                job = context.tasker.controller.post_screencap().wait()
                if not job.succeeded or not active(context, deadline):
                    break
                match = context.run_recognition(params["ocr_node"], job.get())
                if not active(context, deadline):
                    break
                if match and match.hit:
                    x, y, w, h = match.box
                    center = (x + w // 2, y + h // 2)
                    # The first check can click immediately; after a swipe,
                    # wait for the target position to settle across two frames.
                    if initial_check or (
                        previous_center and max(abs(a - b) for a, b in zip(center, previous_center)) <= 4
                    ):
                        log.info("Club flag position confirmed at %s", center)
                        result = context.run_action(params["click_node"], box=(*center, 1, 1))
                        return bool(result and result.success)
                    previous_center = center
                    time.sleep(min(0.15, max(0.0, deadline - time.monotonic())))
                    continue

                if initial_check:
                    log.info("Initial club flag check missed; resetting list")
                    result = context.run_task("社团_复位锦旗列表")
                    if not result or not result.status.succeeded or context.tasker.stopping:
                        log.warning("Club flag list reset failed or stopped")
                        return False
                    initial_check = False
                    deadline = time.monotonic() + params["timeout_ms"] / 1000
                    continue

                if previous_center:                    # One missed reading during the second check is not a reason to scroll past the row.
                    previous_center = None
                    continue
                if deadline - time.monotonic() < 0.65:
                    break
                result = context.run_action(params["swipe_node"])
                if not result or not result.success:
                    log.warning("Club flag list swipe failed")
                    return False

            log.warning("Requested club flag not found before stop or %s ms timeout", params["timeout_ms"])
            return False
        except Exception:
            log.exception("Club flag selection failed")
            return False


@AgentServer.custom_action("DailyRaceSelectStableNumber")
class DailyRaceSelectStableNumber(CustomAction):
    def run(self, context: Context, argv: CustomAction.RunArg) -> bool:
        try:
            params = json.loads(argv.custom_action_param)
            deadline = time.monotonic() + params["timeout_ms"] / 1000
            previous = None
            while active(context, deadline):
                current = read_number(context, params["ocr_node"])
                # A slow screenshot/OCR must never cause a click after timeout.
                if not active(context, deadline):
                    break
                if current is None:
                    # Missing/ambiguous OCR is not an unchanged number. Reset
                    # the baseline so comparison always spans a valid swipe.
                    previous = None
                    time.sleep(min(0.1, max(0, deadline - time.monotonic())))
                    continue

                number, _ = current
                LOG.info("Number before swipe: %s; current: %s", previous, number)
                if previous is not None and number == previous:
                    result = context.run_action(params["click_node"])
                    LOG.info("Stable number %s; fixed-position selection success: %s", number, bool(result and result.success))
                    return bool(result and result.success)

                previous = number
                # Compare fresh readings across one swipe and its settle delay.
                result = context.run_action(params["swipe_node"])
                if not result or not result.success:
                    LOG.error("Comparison swipe failed")
                    return False

            LOG.error("Number comparison stopped or exceeded %s ms", params["timeout_ms"])
            return False
        except Exception:
            LOG.exception("Daily race number comparison failed")
            return False


@AgentServer.custom_action("RewardDerbySpin")
class RewardDerbySpin(CustomAction):
    def run(self, context: Context, argv: CustomAction.RunArg) -> bool:
        log = logging.getLogger("maauma.reward_derby")
        try:
            p = json.loads(argv.custom_action_param)
            interval = p["interval_ms"] / 1000
            timeout = p["stage_timeout_ms"] / 1000
            deadline = time.monotonic() + timeout
            point = None
            skips = 0
            presses = 0
            last_balance = None
            insufficient = False
            dismissed = False
            low_balance = None

            def match(key):
                result = context.run_recognition(p[key], frame)
                return result if result and result.hit else None

            def click(key, box):
                if not active(context, deadline):
                    return False
                result = context.run_action(p[key], box=box)
                return bool(result and result.success)

            while active(context, deadline):
                capture = context.tasker.controller.post_screencap().wait()
                if not capture.succeeded or not active(context, deadline):
                    return False
                frame = capture.get()
                if not insufficient and match("insufficient_node"):
                    dismissed = False
                    insufficient = True
                close = match("close_node")
                if close:
                    if not click("close_node", tuple(close.box)):
                        return False
                    log.info("Closed derby dialog; insufficient=%s", insufficient)
                    dismissed = True
                    point = None
                    low_balance = None
                    # The shared dialog action already waits 1 second.
                    continue

                # Bingo and reward animations obscure the title. Only advance
                # them after a spin and stop if the result never appears.
                if not match("page_node"):
                    if point and not insufficient:
                        if skips >= 16 or not click("spin_node", point):
                            log.warning("Could not advance derby animation")
                            return False
                        skips += 1
                        time.sleep(interval)
                        continue
                    time.sleep(0.2)
                    continue
                if insufficient:
                    if dismissed and not match("insufficient_node"):
                        log.info("Insufficient coins dialog dismissed")
                        return True
                    time.sleep(0.2)
                    continue

                prompt = match("spin_node")
                if prompt:
                    value = read_number_from_frame(context, p["balance_node"], frame)
                    coins = value[0] if value else None
                    if coins is not None and coins < p["cost"]:
                        if low_balance == coins:
                            log.info("Derby finished with %s coins", coins)
                            return True
                        low_balance = coins
                        time.sleep(interval)
                        continue
                    low_balance = None
                    if coins is not None and (last_balance is None or coins < last_balance):
                        deadline = time.monotonic() + timeout
                        last_balance = coins
                        presses = 0
                    if presses >= 3:
                        if coins is None and last_balance is None:
                            log.info("Unreadable balance; prompt unchanged after three attempts")
                            return True
                        log.warning("Derby prompt unchanged; balance=%s", coins)
                        return False
                    x, y, w, h = prompt.box
                    point = (x + w // 2, y + h // 2, 1, 1)
                    skips = 0
                    presses += 1
                    dismissed = False
                    log.info("Derby balance=%s, attempt=%s", coins, presses)
                if point and not click("spin_node", point):
                    return False
                time.sleep(interval)

            log.warning("Derby stopped or no progress for %s seconds", timeout)
            return False
        except Exception:
            log.exception("Derby spin failed")
            return False


def main() -> None:
    Path("debug").mkdir(exist_ok=True)
    logging.basicConfig(
        level=logging.INFO,
        format="%(asctime)s %(levelname)s %(message)s",
        handlers=[
            logging.FileHandler("debug/maauma-agent.log", encoding="utf-8"),
            logging.StreamHandler(),
        ],
    )
    if len(sys.argv) < 2:
        raise SystemExit("This agent is started by MFA with its socket identifier.")
    if not AgentServer.start_up(sys.argv[-1]):
        raise SystemExit("Failed to start MaaUma AgentServer.")
    try:
        AgentServer.join()
    finally:
        AgentServer.shut_down()


if __name__ == "__main__":
    main()
