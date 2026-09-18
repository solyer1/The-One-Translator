import sys
import os

# Add the root directory to the python path to resolve sub-module imports
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))

if __name__ == "__main__":
    from src.ui_main import start_app
    start_app()
